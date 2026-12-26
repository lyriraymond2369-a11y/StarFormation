using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.6 角色信息页模块化重构 + 概念词条悬停 + 浮窗/层级修复 EditMode 验收测试：
    /// 1) 概念关键词链接与悬停弹窗：FormatKeywordRichText(includeLinks: true) 为 5 项核心概念词生成可回查
    ///    KeywordCatalog.Default 的 &lt;link&gt; 标签，页面展示文本均绑定 KeywordLinkHoverRelay 且可弹出对应解释卡；
    /// 2) 向后兼容：BuildStatsSummaryText / FormatRatePercent 与 T22CharacterStatOverridesTests 断言保持一致；
    /// 3) 多页签、置顶与弹窗清理：Open() 将 pageRoot 置为末位兄弟节点；切换页签、切换角色与 Close() 均清理
    ///    残留技能浮窗与概念词条弹窗；
    /// 4) EnemyDetailPageView 跨父级浮窗隔离：sharedTooltip 与敌人详情页父节点不同时 Presenter 不注入共享浮窗，
    ///    技能槽悬停改走内置顶层兜底解释卡（置为最后兄弟节点，避免被 MainPageRoot 遮挡）。
    /// </summary>
    [TestFixture]
    public sealed class T266CharacterInfoPageUiTests
    {
        private static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly (string Token, string KeywordId, string DisplayName)[] ConceptLinks =
        {
            ("【星律】", "kw_concept_star_law", "星律"),
            ("【星频】", "kw_concept_star_freq", "星频"),
            ("【星御】", "kw_concept_star_aegis", "星御"),
            ("【七元法则】", "kw_concept_seven_elements", "七元法则"),
            ("【共振】", "kw_concept_resonance", "共振")
        };

        // ==================================================================
        // 1. 概念关键词链接与悬停弹窗
        // ==================================================================

        [Test]
        public void ConceptKeywords_RenderParseableLinks_AndBindHoverRelays()
        {
            KeywordTextParser parser = new KeywordTextParser(KeywordCatalog.Default);

            // 1) 静态富文本：5 项概念词均生成 <link="kw_concept_...">，并可回查 KeywordCatalog.Default
            string raw = string.Join(string.Empty, ConceptLinks.Select(c => c.Token));
            string rich = CharacterInfoPageView.FormatKeywordRichText(raw, parser);
            Assert.IsFalse(string.IsNullOrEmpty(rich));
            Assert.IsFalse(rich.Contains("\u25B6"), "富文本不得包含禁用字符 U+25B6。");

            List<string> emittedIds = ExtractLinkIds(rich);
            foreach ((string token, string keywordId, string displayName) in ConceptLinks)
            {
                StringAssert.Contains($"<link=\"{keywordId}\">", rich, $"缺少概念词条链接：{token}");
                CollectionAssert.Contains(emittedIds, keywordId);

                Assert.IsTrue(
                    KeywordTooltipCardView.TryParseKeywordLinkId(keywordId, out string parsedTokenText),
                    $"链接 ID 无法解析：{keywordId}");
                KeywordParseResult reparsed = parser.Parse(parsedTokenText);
                Assert.AreEqual(1, reparsed.Keywords.Count, $"链接回查应命中单一词条：{keywordId}");
                Assert.AreEqual(keywordId, reparsed.Keywords[0].Id);
                Assert.AreEqual(displayName, reparsed.Keywords[0].DisplayName);
                Assert.IsTrue(KeywordCatalog.Default.TryGetById(keywordId, out KeywordDefinition definition));
                Assert.AreSame(definition, reparsed.Keywords[0]);
            }

            // 2) 实例化页面：Open 后渲染的文本包含 5 项概念链接，且每个带概念链接的文本都绑定悬停中继
            GameObject host = null;
            GameObject container = null;
            GameObject tooltipHost = null;
            try
            {
                CharacterInfoPageView view = CreateInfoView(out host, out container, out UnitHoverTooltipView tooltip, out tooltipHost);
                List<UnitTemplate> roster = LoadRoster(2);
                view.Open(roster, roster[0].UnitId);

                List<Component> allTexts = CollectTmpTexts(host);
                Assert.Greater(allTexts.Count, 0, "角色信息页应动态构建 TMP 文本。");

                foreach ((string token, string keywordId, string displayName) in ConceptLinks)
                {
                    List<Component> conceptTexts = allTexts
                        .Where(t => ReadText(t).IndexOf($"<link=\"{keywordId}\">", StringComparison.Ordinal) >= 0)
                        .ToList();
                    Assert.Greater(conceptTexts.Count, 0, $"页面未展示带链接的概念词条：{token}");

                    foreach (Component text in conceptTexts)
                    {
                        Component relay = FindRelayComponent(text.gameObject);
                        Assert.IsNotNull(relay, $"带概念链接的文本节点缺少 KeywordLinkHoverRelay：{text.gameObject.name}");
                        AssertRelayBoundTo(relay, text);
                    }
                }

                IList relays = GetPrivateField<object>(view, "_linkHoverRelays") as IList;
                Assert.IsNotNull(relays, "CharacterInfoPageView 缺少 _linkHoverRelays 容器。");
                Assert.Greater(relays.Count, 0, "页面应至少绑定一个关键词悬停中继。");
                foreach (object relay in relays)
                {
                    Assert.IsNotNull(relay, "悬停中继列表不应包含空引用。");
                    AssertRelayBoundTo(relay, null);
                }

                // 3) 悬停弹窗：5 项概念词均可弹出并绑定正确词条（KeywordCatalog.Default 同引用）
                KeywordTooltipCardView card = null;
                foreach ((string token, string keywordId, string displayName) in ConceptLinks)
                {
                    Assert.IsTrue(view.ShowConceptKeywordTooltip(token, new Vector2(160f, 120f)),
                        $"ShowConceptKeywordTooltip 应接受概念词：{token}");
                    Assert.IsTrue(view.IsConceptKeywordPopupVisible, $"概念词弹窗应可见：{token}");

                    card = GetPrivateField<KeywordTooltipCardView>(view, "_runtimeConceptKeywordCard");
                    Assert.IsNotNull(card, "应创建运行时概念词条解释卡。");
                    Assert.IsNotNull(card.BoundKeyword, $"概念词弹窗未绑定词条：{token}");
                    Assert.AreEqual(keywordId, card.BoundKeyword.Id);
                    Assert.AreEqual(displayName, card.BoundKeyword.DisplayName);
                    Assert.IsTrue(KeywordCatalog.Default.TryGetById(keywordId, out KeywordDefinition expected));
                    Assert.AreSame(expected, card.BoundKeyword, "弹窗绑定词条必须来自 KeywordCatalog.Default。");

                    view.HideConceptKeywordTooltip();
                    Assert.IsFalse(view.IsConceptKeywordPopupVisible, $"隐藏后概念词弹窗应不可见：{token}");
                }
            }
            finally
            {
                DestroySafe(tooltipHost);
                DestroySafe(host);
                DestroySafe(container);
            }
        }

        // ==================================================================
        // 2. 向后兼容性
        // ==================================================================

        [Test]
        public void BuildStatsSummaryText_RemainsBackwardCompatible_WithT22Assertions()
        {
            UnitTemplate overridden = new UnitTemplate(
                "T266_UI_OVERRIDDEN",
                RoleType.DPS,
                100,
                30,
                8,
                12,
                rarity: RarityTier.OneStar,
                element: ElementType.Pyro,
                critRate: 0.30,
                critResist: 0.40,
                blockRate: 0.25,
                pierceRate: 0.50,
                maxUltimatePoints: 8);
            CharacterProfile overriddenProfile = CharacterProfileCatalog.Default.Resolve(
                overridden.UnitId, overridden.RoleType, TeamSide.Player);
            string overriddenSummary = CharacterInfoPageView.BuildStatsSummaryText(overridden, overriddenProfile);
            StringAssert.Contains("定位：", overriddenSummary);
            StringAssert.Contains("星级：", overriddenSummary);
            StringAssert.Contains("HP：100", overriddenSummary);
            StringAssert.Contains("ATK：30", overriddenSummary);
            StringAssert.Contains("DEF：8", overriddenSummary);
            StringAssert.Contains("SPD：12", overriddenSummary);
            StringAssert.Contains("暴击率：30%", overriddenSummary);
            StringAssert.Contains("防暴率：40%", overriddenSummary);
            StringAssert.Contains("格挡率：25%", overriddenSummary);
            StringAssert.Contains("破击率：50%", overriddenSummary);
            StringAssert.Contains("【星律】：8", overriddenSummary);

            UnitTemplate defaults = new UnitTemplate(
                "T266_UI_DEFAULTS",
                RoleType.DPS,
                100,
                30,
                8,
                12,
                rarity: RarityTier.OneStar);
            CharacterProfile defaultsProfile = CharacterProfileCatalog.Default.Resolve(
                defaults.UnitId, defaults.RoleType, TeamSide.Player);
            string defaultsSummary = CharacterInfoPageView.BuildStatsSummaryText(defaults, defaultsProfile);
            StringAssert.Contains("暴击率：20%", defaultsSummary);
            StringAssert.Contains("防暴率：5%", defaultsSummary);
            StringAssert.Contains("格挡率：5%", defaultsSummary);
            StringAssert.Contains("破击率：20%", defaultsSummary);
            StringAssert.Contains("【星律】：6", defaultsSummary);

            UnitTemplate partial = new UnitTemplate(
                "T266_UI_PARTIAL",
                RoleType.Tank,
                100,
                30,
                8,
                12,
                rarity: RarityTier.OneStar,
                critRate: 0.125,
                maxUltimatePoints: 7);
            CharacterProfile partialProfile = CharacterProfileCatalog.Default.Resolve(
                partial.UnitId, partial.RoleType, TeamSide.Player);
            string partialSummary = CharacterInfoPageView.BuildStatsSummaryText(partial, partialProfile);
            StringAssert.Contains("暴击率：12.5%", partialSummary);
            StringAssert.Contains("防暴率：20%", partialSummary);
            StringAssert.Contains("格挡率：25%", partialSummary);
            StringAssert.Contains("破击率：5%", partialSummary);
            StringAssert.Contains("【星律】：7", partialSummary);

            Assert.AreEqual("12.5%", CharacterInfoPageView.FormatRatePercent(0.125));
            Assert.AreEqual("30%", CharacterInfoPageView.FormatRatePercent(0.30));
            Assert.AreEqual(string.Empty, CharacterInfoPageView.BuildStatsSummaryText(null, null));
        }

        // ==================================================================
        // 3. 页签置顶与弹窗清理
        // ==================================================================

        [Test]
        public void Open_BringsPageRootToTop_AndTabUnitClose_ClearSkillTooltipAndConceptPopup()
        {
            GameObject host = null;
            GameObject container = null;
            GameObject tooltipHost = null;
            try
            {
                CharacterInfoPageView view = CreateInfoView(out host, out container, out UnitHoverTooltipView tooltip, out tooltipHost);
                List<UnitTemplate> roster = LoadRoster(2);

                view.Open(roster, roster[0].UnitId);

                // Open() 必须把 pageRoot 置顶（最后兄弟节点）
                Assert.IsTrue(view.IsVisible, "Open 后角色信息页应可见。");
                Assert.AreEqual(
                    container.transform.childCount - 1,
                    host.transform.GetSiblingIndex(),
                    "Open() 必须调用 SetAsLastSibling 将 pageRoot 置顶。");

                // 切页签：技能槽浮窗 + 概念词弹窗同时被清理
                AssertSkillAndConceptPopupsCanShow(view, tooltip);
                view.SelectDetailTab(CharacterInfoPageView.DetailTabKind.BaseStats);
                Assert.AreEqual(CharacterInfoPageView.DetailTabKind.BaseStats, view.CurrentDetailTab);
                Assert.AreEqual(CharacterInfoPageView.LeftViewMode.Stats, view.CurrentViewMode);
                Assert.IsFalse(tooltip.IsVisible, "切换页签后必须隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "切换页签后必须隐藏概念词条弹窗。");

                // 切回信息页签再切换角色：两种弹窗同样自动清理
                view.SelectDetailTab(CharacterInfoPageView.DetailTabKind.Info);
                AssertSkillAndConceptPopupsCanShow(view, tooltip);
                string secondId = roster[1].UnitId;
                Assert.AreNotEqual(roster[0].UnitId, secondId);
                view.SelectUnit(secondId);
                Assert.AreEqual(secondId, view.SelectedUnitId);
                Assert.IsFalse(tooltip.IsVisible, "切换角色后必须隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "切换角色后必须隐藏概念词条弹窗。");

                // Close()：页面隐藏且两种弹窗清理
                AssertSkillAndConceptPopupsCanShow(view, tooltip);
                view.Close();
                Assert.IsFalse(view.IsVisible, "Close 后角色信息页应不可见。");
                Assert.IsFalse(tooltip.IsVisible, "Close 后必须隐藏技能槽悬停浮窗。");
                Assert.IsFalse(view.IsConceptKeywordPopupVisible, "Close 后必须隐藏概念词条弹窗。");
            }
            finally
            {
                DestroySafe(tooltipHost);
                DestroySafe(host);
                DestroySafe(container);
            }
        }

        // ==================================================================
        // 4. EnemyDetailPageView 跨父级浮窗隔离
        // ==================================================================

        [Test]
        public void EnemyDetail_CrossParentSharedTooltip_IsNotInjected_AndUsesTopLevelFallbackCard()
        {
            GameObject canvasRoot = null;
            try
            {
                canvasRoot = new GameObject("T266_MainCanvas", typeof(RectTransform), typeof(Canvas));
                Canvas canvas = canvasRoot.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;

                GameObject mainPageRoot = new GameObject("MainPageRoot", typeof(RectTransform));
                mainPageRoot.transform.SetParent(canvasRoot.transform, false);

                // 共享悬停浮窗挂在 MainPageRoot 下（跨父级）
                GameObject sharedTooltipHost = new GameObject("SharedTooltip", typeof(RectTransform));
                sharedTooltipHost.transform.SetParent(mainPageRoot.transform, false);
                UnitHoverTooltipView sharedTooltip = sharedTooltipHost.AddComponent<UnitHoverTooltipView>();

                GameObject battleHost = new GameObject("T266_MainBattleView", typeof(RectTransform));
                battleHost.transform.SetParent(canvasRoot.transform, false);
                MainBattleView mainBattleView = battleHost.AddComponent<MainBattleView>();
                SetPrivateField(mainBattleView, "hoverTooltipView", sharedTooltip);

                GameObject presenterHost = new GameObject("T266_Presenter", typeof(RectTransform));
                presenterHost.transform.SetParent(canvasRoot.transform, false);
                GameSessionPresenter presenter = presenterHost.AddComponent<GameSessionPresenter>();
                SetPrivateField(presenter, "mainBattleView", mainBattleView);
                SetPrivateField(presenter, "mainPageRoot", mainPageRoot);

                IList enemyUnits = GetPrivateField<object>(presenter, "_enemyUnits") as IList;
                Assert.IsNotNull(enemyUnits, "Presenter 缺少 _enemyUnits 列表。");
                enemyUnits.Add(new CharacterBase(
                    RoleType.Tank,
                    TeamSide.Enemy,
                    1,
                    randomSource: null,
                    instanceId: "S1_铁盾哨兵",
                    maxHpOverride: 145,
                    attackOverride: 20,
                    defenseOverride: 12,
                    speedOverride: 8));

                MethodInfo handler = typeof(GameSessionPresenter).GetMethod(
                    "HandleEnemyDetailRequested",
                    PrivateInstance);
                Assert.IsNotNull(handler, "Missing private method: HandleEnemyDetailRequested");
                handler.Invoke(presenter, null);

                EnemyDetailPageView detail = presenter.EnemyDetailPage;
                Assert.IsNotNull(detail, "Presenter 应创建并打开敌人详情页。");
                Assert.IsTrue(detail.IsVisible, "敌人详情页应可见。");
                Assert.AreEqual("S1_铁盾哨兵", detail.SelectedUnitId);

                // 跨父级：共享浮窗在 MainPageRoot 下，敌人详情页在 MainCanvas 根下
                Assert.AreEqual(mainPageRoot.transform, sharedTooltip.transform.parent);
                Assert.AreEqual(canvasRoot.transform, detail.transform.parent);
                Assert.AreNotEqual(sharedTooltip.transform.parent, detail.transform.parent);

                UnitHoverTooltipView injected = GetPrivateField<UnitHoverTooltipView>(detail, "hoverTooltipView");
                Assert.IsNull(injected, "跨父级时 Presenter 不得把 MainPageRoot 下的共享浮窗注入敌人详情页。");

                // 技能槽悬停应走内置顶层兜底解释卡，并置于末位避免被 MainPageRoot 遮挡
                detail.ShowSkillSlotTooltip(EnemyDetailPageView.SkillSlotKind.Passive, new Vector2(320f, 240f));
                KeywordTooltipCardView fallbackCard = GetPrivateField<KeywordTooltipCardView>(detail, "_runtimeSkillFallbackCard");
                Assert.IsNotNull(fallbackCard, "无共享浮窗时应创建内置技能兜底解释卡。");
                Assert.IsTrue(fallbackCard.IsVisible, "兜底技能解释卡应处于可见态。");
                Assert.AreEqual(canvasRoot.transform, fallbackCard.transform.parent,
                    "兜底技能解释卡应挂载在顶层 Canvas 根节点，而非 MainPageRoot 内。");
                Assert.AreEqual(
                    canvasRoot.transform.childCount - 1,
                    fallbackCard.transform.GetSiblingIndex(),
                    "兜底技能解释卡应置为顶层最后兄弟节点，避免与 MainPageRoot 遮挡。");
                Assert.Greater(
                    fallbackCard.transform.GetSiblingIndex(),
                    mainPageRoot.transform.GetSiblingIndex(),
                    "兜底技能解释卡层级必须高于 MainPageRoot。");
            }
            finally
            {
                DestroySafe(canvasRoot);
            }
        }

        // ==================================================================
        // 5. 战斗演算 / 阵型锁定阶段禁止打开备战专属详情页
        // ==================================================================

        [Test]
        public void DetailPageRequests_AreBlocked_WhenBattlePlayingOrFormationLocked()
        {
            GameObject canvasRoot = null;
            GameObject infoHost = null;
            GameObject infoContainer = null;
            GameObject tooltipHost = null;
            try
            {
                canvasRoot = new GameObject("T266_DetailGate_MainCanvas", typeof(RectTransform), typeof(Canvas));
                GameObject mainPageRoot = new GameObject("MainPageRoot", typeof(RectTransform));
                mainPageRoot.transform.SetParent(canvasRoot.transform, false);

                GameObject battleHost = new GameObject("T266_DetailGate_MainBattleView", typeof(RectTransform));
                battleHost.transform.SetParent(canvasRoot.transform, false);
                MainBattleView mainBattleView = battleHost.AddComponent<MainBattleView>();
                // 只需最小配置即可承载处理函数的调用
                mainBattleView.InitializeIfNeeded();

                CharacterInfoPageView infoView = CreateInfoView(
                    out infoHost,
                    out infoContainer,
                    out UnitHoverTooltipView _,
                    out tooltipHost);
                infoContainer.transform.SetParent(canvasRoot.transform, false);

                GameObject presenterHost = new GameObject("T266_DetailGate_Presenter", typeof(RectTransform));
                presenterHost.transform.SetParent(canvasRoot.transform, false);
                GameSessionPresenter presenter = presenterHost.AddComponent<GameSessionPresenter>();
                SetPrivateField(presenter, "mainBattleView", mainBattleView);
                SetPrivateField(presenter, "mainPageRoot", mainPageRoot);
                SetPrivateField(presenter, "characterInfoPageView", infoView);

                List<UnitTemplate> roster = LoadRoster(2);
                SetPrivateField(presenter, "_draftService", new SpriteDraftService(roster, new SeededRandomSource(7), new GameConfig()));

                GridFormation formation = new GridFormation(new GameConfig());
                SetPrivateField(presenter, "_playerFormationStorage", formation);

                IList enemyUnits = GetPrivateField<object>(presenter, "_enemyUnits") as IList;
                Assert.IsNotNull(enemyUnits, "Presenter 缺少 _enemyUnits 列表。");
                enemyUnits.Add(new CharacterBase(
                    RoleType.Tank,
                    TeamSide.Enemy,
                    1,
                    randomSource: null,
                    instanceId: "S1_铁盾哨兵",
                    maxHpOverride: 145,
                    attackOverride: 20,
                    defenseOverride: 12,
                    speedOverride: 8));

                MethodInfo characterHandler = typeof(GameSessionPresenter).GetMethod(
                    "HandleCharacterInfoRequested",
                    PrivateInstance);
                MethodInfo enemyHandler = typeof(GameSessionPresenter).GetMethod(
                    "HandleEnemyDetailRequested",
                    PrivateInstance);
                Assert.IsNotNull(characterHandler, "Missing private method: HandleCharacterInfoRequested");
                Assert.IsNotNull(enemyHandler, "Missing private method: HandleEnemyDetailRequested");

                // 正向对照：备战期未锁定时两个请求均可打开对应详情页
                characterHandler.Invoke(presenter, null);
                Assert.IsTrue(infoView.IsVisible, "备战期未锁定时应可打开角色信息页。");
                characterHandler.Invoke(presenter, null);

                enemyHandler.Invoke(presenter, null);
                EnemyDetailPageView detail = presenter.EnemyDetailPage;
                Assert.IsNotNull(detail, "备战期未锁定时应创建并打开敌人详情页。");
                Assert.IsTrue(detail.IsVisible, "备战期未锁定时敌人详情页应可见。");

                // 清理：关闭页面，保持干净基线
                infoView.Close();
                detail.Close();
                Assert.IsFalse(infoView.IsVisible);
                Assert.IsFalse(detail.IsVisible);

                // 1) 战斗演算中（_isBattlePlaying == true）：两个请求均不得打开页面
                SetPrivateField(presenter, "_isBattlePlaying", true);
                characterHandler.Invoke(presenter, null);
                enemyHandler.Invoke(presenter, null);
                Assert.IsFalse(infoView.IsVisible, "战斗演算中不得打开角色信息页。");
                Assert.IsFalse(detail.IsVisible, "战斗演算中不得打开敌人详情页。");

                // 2) 阵型锁定中（_playerFormationStorage.IsLocked == true）：两个请求均不得打开页面
                SetPrivateField(presenter, "_isBattlePlaying", false);
                formation.LockFormation();
                Assert.IsTrue(formation.IsLocked);
                characterHandler.Invoke(presenter, null);
                enemyHandler.Invoke(presenter, null);
                Assert.IsFalse(infoView.IsVisible, "阵型锁定时不得打开角色信息页。");
                Assert.IsFalse(detail.IsVisible, "阵型锁定时不得打开敌人详情页。");

                // 3) 解锁并退出战斗后恢复可打开
                formation.UnlockFormation();
                characterHandler.Invoke(presenter, null);
                enemyHandler.Invoke(presenter, null);
                Assert.IsTrue(infoView.IsVisible, "解锁后应恢复打开角色信息页。");
                Assert.IsTrue(detail.IsVisible, "解锁后应恢复打开敌人详情页。");
            }
            finally
            {
                DestroySafe(canvasRoot);
                DestroySafe(tooltipHost);
                DestroySafe(infoHost);
                DestroySafe(infoContainer);
            }
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        private static CharacterInfoPageView CreateInfoView(
            out GameObject host,
            out GameObject container,
            out UnitHoverTooltipView tooltip,
            out GameObject tooltipHost)
        {
            container = new GameObject("T266_InfoContainer", typeof(RectTransform));
            host = new GameObject("T266_InfoPage", typeof(RectTransform));
            host.transform.SetParent(container.transform, false);

            // 后创建兄弟节点，确保页面初始不在末位
            GameObject blocker = new GameObject("T266_LaterSibling", typeof(RectTransform));
            blocker.transform.SetParent(container.transform, false);

            GameObject leftPanel = new GameObject("LeftPanel", typeof(RectTransform));
            leftPanel.transform.SetParent(host.transform, false);
            GameObject infoPanelRoot = new GameObject("InfoPanelRoot", typeof(RectTransform));
            infoPanelRoot.transform.SetParent(leftPanel.transform, false);
            GameObject statsPanelRoot = new GameObject("StatsPanelRoot", typeof(RectTransform));
            statsPanelRoot.transform.SetParent(leftPanel.transform, false);

            Component displayNameText = CreateTmpText("DisplayName", leftPanel.transform);
            Component titleText = CreateTmpText("Title", leftPanel.transform);
            Component statsSummaryText = CreateTmpText("StatsSummary", leftPanel.transform);

            // 悬停浮窗挂在独立宿主上，便于断言页面切换/Close 是否清理
            tooltipHost = new GameObject("T266_TooltipHost", typeof(RectTransform));
            tooltip = tooltipHost.AddComponent<UnitHoverTooltipView>();

            CharacterInfoPageView view = host.AddComponent<CharacterInfoPageView>();
            SetPrivateField(view, "pageRoot", host);
            SetPrivateField(view, "infoPanelRoot", infoPanelRoot);
            SetPrivateField(view, "statsPanelRoot", statsPanelRoot);
            SetPrivateField(view, "displayNameText", displayNameText);
            SetPrivateField(view, "titleText", titleText);
            SetPrivateField(view, "statsSummaryText", statsSummaryText);
            SetPrivateField(view, "hoverTooltipView", tooltip);
            view.InitializeIfNeeded();
            return view;
        }

        private static List<UnitTemplate> LoadRoster(int count)
        {
            IReadOnlyList<CharacterDefinition> definitions = CharacterTemplateCatalog.Default.All;
            Assert.GreaterOrEqual(definitions.Count, count, "默认角色模板不足以构造测试 Roster。");
            var roster = new List<UnitTemplate>(count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < definitions.Count && roster.Count < count; i++)
            {
                UnitTemplate template = definitions[i].ToUnitTemplate();
                if (template == null || !seen.Add(template.UnitId))
                {
                    continue;
                }

                roster.Add(template);
            }

            Assert.AreEqual(count, roster.Count, "未能收集到足够数量的唯一角色模板。");
            return roster;
        }

        private static void AssertSkillAndConceptPopupsCanShow(CharacterInfoPageView view, UnitHoverTooltipView tooltip)
        {
            view.ShowSkillSlotTooltip(CharacterInfoPageView.SkillSlotKind.Passive, new Vector2(120f, 120f));
            Assert.IsTrue(tooltip.IsVisible, "ShowSkillSlotTooltip 后技能浮窗应可见。");
            Assert.IsTrue(view.ShowConceptKeywordTooltip("【星律】", new Vector2(240f, 120f)),
                "ShowConceptKeywordTooltip 应接受【星律】。");
            Assert.IsTrue(view.IsConceptKeywordPopupVisible, "概念词条弹窗应可见。");
        }

        private static Component CreateTmpText(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI must be available in the editor.");
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent(tmpType);
        }

        private static List<Component> CollectTmpTexts(GameObject root)
        {
            var result = new List<Component>();
            Component[] components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component != null
                    && component.GetType().FullName == "TMPro.TextMeshProUGUI")
                {
                    result.Add(component);
                }
            }

            return result;
        }

        private static Component FindRelayComponent(GameObject target)
        {
            MonoBehaviour[] behaviours = target.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour != null && behaviour.GetType().Name == "KeywordLinkHoverRelay")
                {
                    return behaviour;
                }
            }

            return null;
        }

        private static void AssertRelayBoundTo(object relay, Component expectedText)
        {
            Type relayType = relay.GetType();
            FieldInfo targetField = relayType.GetField("_targetText", PrivateInstance);
            FieldInfo catalogField = relayType.GetField("_catalogProvider", PrivateInstance);
            FieldInfo hoveredField = relayType.GetField("_onLinkHovered", PrivateInstance);
            FieldInfo exitedField = relayType.GetField("_onLinkExited", PrivateInstance);
            Assert.IsNotNull(targetField, "KeywordLinkHoverRelay 缺少 _targetText。");
            Assert.IsNotNull(catalogField, "KeywordLinkHoverRelay 缺少 _catalogProvider。");
            Assert.IsNotNull(hoveredField, "KeywordLinkHoverRelay 缺少 _onLinkHovered。");
            Assert.IsNotNull(exitedField, "KeywordLinkHoverRelay 缺少 _onLinkExited。");

            object target = targetField.GetValue(relay);
            Assert.IsNotNull(target, "KeywordLinkHoverRelay 未绑定目标文本。");
            if (expectedText != null)
            {
                Assert.AreSame(expectedText, target, "KeywordLinkHoverRelay 绑定到了错误的文本节点。");
            }

            Assert.IsNotNull(catalogField.GetValue(relay), "KeywordLinkHoverRelay 未绑定词条目录提供器。");
            Assert.IsNotNull(hoveredField.GetValue(relay), "KeywordLinkHoverRelay 未绑定悬停回调。");
            Assert.IsNotNull(exitedField.GetValue(relay), "KeywordLinkHoverRelay 未绑定移出回调。");

            string text = ReadText((Component)target);
            Assert.IsTrue(
                text.IndexOf("<link=", StringComparison.Ordinal) >= 0,
                "绑定了悬停中继的文本必须包含 <link> 标签：" + text);
        }

        private static List<string> ExtractLinkIds(string richText)
        {
            const string marker = "<link=\"";
            var ids = new List<string>();
            int index = 0;
            while (index < richText.Length)
            {
                int start = richText.IndexOf(marker, index, StringComparison.Ordinal);
                if (start < 0)
                {
                    break;
                }

                start += marker.Length;
                int end = richText.IndexOf('"', start);
                Assert.Greater(end, start, "富文本 <link> 标记缺少结束引号：" + richText);
                ids.Add(richText.Substring(start, end - start));
                index = end + 1;
            }

            return ids;
        }

        private static string ReadText(Component textComponent)
        {
            Assert.IsNotNull(textComponent, "文本组件为空。");
            PropertyInfo textProperty = textComponent.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(textProperty, "Missing text property on " + textComponent.GetType().Name);
            return textProperty.GetValue(textComponent, null) as string ?? string.Empty;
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
            object value = field.GetValue(target);
            if (value == null)
            {
                return default;
            }

            return (T)value;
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
