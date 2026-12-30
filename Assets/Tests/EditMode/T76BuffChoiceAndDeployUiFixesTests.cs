using System;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Relic;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T76 选 Buff 卡片系列名展示、描述区纵向滚动防截断与布阵页 Buff 池移除 EditMode 验收测试。
    /// 注：StarGrid.Tests.EditMode.asmdef 不直接引用 Unity.TextMeshPro，统一通过反射创建与读写 TextMeshProUGUI。
    /// </summary>
    [TestFixture]
    public sealed class T76BuffChoiceAndDeployUiFixesTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void BuffChoiceCardView_DisplaysSeriesNameAndTier_ForV2SeriesBuffs_AndFallsBackForV1()
        {
            Assert.AreEqual("坍缩", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.Collapse));
            Assert.AreEqual("蚀变", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.Corrosion));
            Assert.AreEqual("霜镜", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.FrostMirror));
            Assert.AreEqual("壁垒", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.Bastion));
            Assert.AreEqual("变轨", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.OrbitShift));
            Assert.AreEqual("谐振", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.Resonance));
            Assert.AreEqual("连星", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.TwinStar));
            Assert.AreEqual("星雨", BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.Starfall));
            Assert.AreEqual(string.Empty, BuffChoiceCardView.FormatSeriesDisplayName(BuffSeries.None));

            BuffDefinition star1Collapse = BuffDefinition.CreateSeriesBuff(
                "t76_collapse_1",
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                BuffTier.Star1,
                BuffSourceChannel.StandardPool,
                displayName: "引力压迫",
                description: "攻击时施加【受伤提升-15】。");

            BuffDefinition star2Corrosion = BuffDefinition.CreateSeriesBuff(
                "t76_corrosion_2",
                new[] { new BuffSeriesPoint(BuffSeries.Corrosion, 1) },
                BuffTier.Star2,
                BuffSourceChannel.StandardPool,
                displayName: "酸蚀蔓延",
                description: "每回合施加【防御降低-10】。");

            BuffDefinition star3EventFrost = BuffDefinition.CreateSeriesBuff(
                "t76_frost_3",
                new[] { new BuffSeriesPoint(BuffSeries.FrostMirror, 2) },
                BuffTier.Star3Event,
                BuffSourceChannel.Event,
                displayName: "镜面折射",
                description: "受击时返还【护盾-40】。");

            BuffDefinition fusionExDual = BuffDefinition.CreateSeriesBuff(
                "t76_fusion_ex",
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.Collapse, 1),
                    new BuffSeriesPoint(BuffSeries.Corrosion, 1)
                },
                BuffTier.FusionEx,
                BuffSourceChannel.ShopFusion,
                sourceBuffIds: new[] { "t76_collapse_1", "t76_corrosion_2" },
                displayName: "奇点蚀界",
                description: "双系融合效果。");

            var legacyV1 = new BuffDefinition(
                "t76_legacy_v1",
                "旧版强攻",
                BuffEffectType.GlobalAttackFlat,
                5,
                "全队攻击提升。",
                BuffCategory.BaseStat,
                "全队",
                3,
                rarity: RarityTier.OneStar);

            GameObject cardGo = null;
            try
            {
                BuffChoiceCardView card = CreateCardHost(out cardGo, out _, out Component badgeText, out _);

                card.Bind(star1Collapse, 0);
                string badge1 = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("坍缩", badge1);
                StringAssert.Contains("1星", badge1);
                StringAssert.DoesNotContain("基础数值", badge1);
                StringAssert.DoesNotContain("\u25B6", badge1);

                card.Bind(star2Corrosion, 0);
                string badge2 = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("蚀变", badge2);
                StringAssert.Contains("2星", badge2);
                StringAssert.DoesNotContain("基础数值", badge2);

                card.Bind(star3EventFrost, 0);
                string badge3 = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("霜镜", badge3);
                StringAssert.Contains("事件 3星", badge3);
                Assert.AreEqual("事件 3星", card.DisplayedRarityBadge);

                card.Bind(fusionExDual, 0);
                string badgeEx = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("坍缩 / 蚀变", badgeEx);
                StringAssert.Contains("融合 EX", badgeEx);
                Assert.AreEqual("融合 EX", card.DisplayedRarityBadge);

                card.Bind(legacyV1, 0);
                string badgeV1 = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("基础数值", badgeV1);
                StringAssert.Contains("1星", badgeV1);
            }
            finally
            {
                DestroySafe(cardGo);
            }
        }

        [Test]
        public void BuffChoiceCardView_WrapsDescriptionInVerticalScrollRect_DisablesEllipsis_AndPreservesClick()
        {
            GameObject cardGo = null;
            try
            {
                BuffChoiceCardView card = CreateCardHost(out cardGo, out Button selectBtn, out _, out Component descText);
                // 将初始 overflowMode 置为 Ellipsis (enum value 1)，验证 Bind 后强制改为 Overflow (enum value 0)
                SetTmpEnumProperty(descText, "overflowMode", "Ellipsis");

                string longDesc = string.Join(" ", new[]
                {
                    "开战获得【护盾-80】，并在每次行动后对目标附加【受伤提升-15】与【防御降低-10】。",
                    "当场上有至少两名友方单位处于前排时，额外触发【伤害提升-20】与【生命恢复-12】。",
                    "若本回合内触发过任意元素反应，则下一次释放大招时额外获得【暴击提升-25】且不消耗储备层数。"
                });

                BuffDefinition buff = BuffDefinition.CreateSeriesBuff(
                    "t76_long_desc_buff",
                    new[] { new BuffSeriesPoint(BuffSeries.Starfall, 1) },
                    BuffTier.Star2,
                    BuffSourceChannel.StandardPool,
                    displayName: "星雨倾泻",
                    description: longDesc);

                string selectedId = null;
                card.Selected += id => selectedId = id;

                card.Bind(buff, 0);

                ScrollRect scrollRect = card.DescriptionScrollRect;
                Assert.IsNotNull(scrollRect, "描述区应自动包装为 ScrollRect。");
                Assert.IsTrue(scrollRect.vertical, "描述区 ScrollRect 应开启 vertical。");
                Assert.IsFalse(scrollRect.horizontal, "描述区 ScrollRect 应关闭 horizontal。");
                Assert.IsNull(scrollRect.verticalScrollbar, "短文本/默认态不应生成多余滚动条。");
                Assert.IsNotNull(scrollRect.viewport, "ScrollRect 应配置 viewport。");
                Assert.IsNotNull(scrollRect.viewport.GetComponent<RectMask2D>(), "viewport 应挂载 RectMask2D。");
                Assert.AreSame(descText.GetComponent<RectTransform>(), scrollRect.content, "ScrollRect.content 应指向 descriptionText。");

                ContentSizeFitter fitter = descText.GetComponent<ContentSizeFitter>();
                Assert.IsNotNull(fitter, "descriptionText 应挂载 ContentSizeFitter。");
                Assert.AreEqual(ContentSizeFitter.FitMode.PreferredSize, fitter.verticalFit);
                Assert.AreEqual("Overflow", ReadTmpProperty<object>(descText, "overflowMode").ToString(), "应禁用省略号截断并改为 Overflow。");
                Assert.IsTrue(((Graphic)descText).raycastTarget, "descriptionText 应保持 raycastTarget 以支持词条悬停与滚轮。");

                selectBtn.onClick.Invoke();
                Assert.AreEqual("t76_long_desc_buff", selectedId, "卡片点击选择交互不应被滚动容器阻断。");
            }
            finally
            {
                DestroySafe(cardGo);
            }
        }

        [Test]
        public void MainBattleView_HidesDeployBuffBar_WhileKeepingMainPlayerBuffBarIntact()
        {
            GameObject rootGo = null;
            try
            {
                rootGo = new GameObject("T76_MainBattleView_Host", typeof(RectTransform), typeof(Canvas));
                MainBattleView view = rootGo.AddComponent<MainBattleView>();

                Component mainBuffText = CreateTmpObject("PlayerBuffListText", rootGo.transform);

                var panelDeployGo = new GameObject("Panel_Deploy", typeof(RectTransform));
                panelDeployGo.transform.SetParent(rootGo.transform, false);

                var deployBuffBarGo = new GameObject("DeployBuffBar", typeof(RectTransform), typeof(Image));
                deployBuffBarGo.transform.SetParent(panelDeployGo.transform, false);

                Component deployBuffText = CreateTmpObject("BuffList", deployBuffBarGo.transform);
                WriteTmpProperty(deployBuffText, "text", "占位文本");

                SetPrivateField(view, "playerBuffListText", mainBuffText);
                SetPrivateField(view, "panelDeploy", panelDeployGo);
                SetPrivateField(view, "deployBuffListText", deployBuffText);

                BuffDefinition buff = BuffDefinition.CreateSeriesBuff(
                    "t76_deploy_test_buff",
                    new[] { new BuffSeriesPoint(BuffSeries.Bastion, 1) },
                    BuffTier.Star1,
                    BuffSourceChannel.StandardPool,
                    displayName: "壁垒护盾",
                    description: "开战获得【护盾-50】。");

                view.InitializeIfNeeded();
                view.UpdatePlayerBuffBar(new[] { buff }, new[] { RelicCatalog.Default.GetByRarity(RarityTier.OneStar)[0] });
                view.SetDeployModalVisible(true);

                Assert.IsTrue(panelDeployGo.activeSelf, "布阵弹窗应保持打开。");
                Assert.IsFalse(deployBuffBarGo.activeSelf, "布阵页左侧 DeployBuffBar 容器应被隐藏。");
                Assert.AreEqual(string.Empty, ReadTmpProperty<string>(deployBuffText, "text"), "deployBuffListText 应清空且不再写入 Buff/遗物文本。");
                Assert.IsFalse(((Graphic)deployBuffText).raycastTarget, "deployBuffListText 不应拦截射线。");
                StringAssert.Contains("壁垒护盾", ReadTmpProperty<string>(mainBuffText, "text"), "主界面左侧我方 Buff 栏应继续正常显示。");
            }
            finally
            {
                DestroySafe(rootGo);
            }
        }

        private static BuffChoiceCardView CreateCardHost(
            out GameObject cardGo,
            out Button selectButton,
            out Component categoryBadgeText,
            out Component descriptionText)
        {
            cardGo = new GameObject("T76_BuffChoiceCard_Host", typeof(RectTransform), typeof(Image), typeof(Button));
            RectTransform cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.sizeDelta = new Vector2(380f, 440f);
            selectButton = cardGo.GetComponent<Button>();

            categoryBadgeText = CreateTmpObject("CategoryBadge", cardGo.transform);
            descriptionText = CreateTmpObject("Description", cardGo.transform);
            descriptionText.GetComponent<RectTransform>().sizeDelta = new Vector2(332f, 132f);

            BuffChoiceCardView card = cardGo.AddComponent<BuffChoiceCardView>();
            SetPrivateField(card, "selectButton", selectButton);
            SetPrivateField(card, "categoryBadgeText", categoryBadgeText);
            SetPrivateField(card, "descriptionText", descriptionText);
            selectButton.onClick.AddListener(() =>
            {
                MethodInfo handleClicked = typeof(BuffChoiceCardView).GetMethod("HandleClicked", PrivateInstance);
                handleClicked?.Invoke(card, null);
            });
            return card;
        }

        private static Component CreateTmpObject(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "无法加载 TMPro.TextMeshProUGUI 类型。");

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Component comp = go.AddComponent(tmpType);
            Assert.IsNotNull(comp, $"未能挂载 TextMeshProUGUI 到 {name}。");
            return comp;
        }

        private static T ReadTmpProperty<T>(Component target, string propertyName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(prop, $"Missing property '{propertyName}' on {target.GetType().Name}.");
            return (T)prop.GetValue(target);
        }

        private static void WriteTmpProperty(Component target, string propertyName, object value)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(prop, $"Missing property '{propertyName}' on {target.GetType().Name}.");
            prop.SetValue(target, value);
        }

        private static void SetTmpEnumProperty(Component target, string propertyName, string enumName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(prop, $"Missing property '{propertyName}' on {target.GetType().Name}.");
            object parsed = Enum.Parse(prop.PropertyType, enumName, ignoreCase: false);
            prop.SetValue(target, parsed);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field '{fieldName}' on {target.GetType().Name}.");
            field.SetValue(target, value);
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
