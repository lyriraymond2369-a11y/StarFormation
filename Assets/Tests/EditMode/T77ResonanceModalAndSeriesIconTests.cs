using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Buff;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T77 共鸣改版（4/8/12 + 单选项同步弹窗队列）、8 系列透明 PNG 图标与选卡 (X/20) 进度 EditMode 测试。
    /// </summary>
    [TestFixture]
    public sealed class T77ResonanceModalAndSeriesIconTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void T77_01_BuffSystem_ResonanceQueue_TriggersAt4_8_12_SequentialAndNoDuplicate()
        {
            BuffDefinition c1 = BuffDefinition.CreateSeriesBuff(
                "t77_col_1",
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                BuffTier.Star2,
                BuffSourceChannel.StandardPool,
                displayName: "坍缩一");
            BuffDefinition c2 = BuffDefinition.CreateSeriesBuff(
                "t77_col_2",
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 2) },
                BuffTier.Star2,
                BuffSourceChannel.StandardPool,
                displayName: "坍缩二");
            BuffDefinition jumpDual = BuffDefinition.CreateSeriesBuff(
                "t77_jump_dual",
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.Collapse, 8),
                    new BuffSeriesPoint(BuffSeries.OrbitShift, 4)
                },
                BuffTier.Star2,
                BuffSourceChannel.StandardPool,
                displayName: "跨档跃迁");

            var system = new BuffSystem(new[] { c1, c2, jumpDual });

            Assert.IsTrue(system.TryGrantBuffDirect("t77_col_1", out _));
            Assert.IsFalse(system.HasPendingResonanceChoices, "2 点不应触发 4 点共鸣。");
            Assert.AreEqual(1, system.CountOwnedUniqueSeriesBuffs(BuffSeries.Collapse));

            // 达到 4 点 -> 入队 collapse_tier4
            Assert.IsTrue(system.TryGrantBuffDirect("t77_col_2", out _));
            Assert.IsTrue(system.HasPendingResonanceChoices);
            Assert.AreEqual(1, system.PendingResonanceCount);
            Assert.AreEqual("collapse_tier4", system.PeekPendingResonanceStage().StageKey);
            Assert.AreEqual(2, system.CountOwnedUniqueSeriesBuffs(BuffSeries.Collapse));

            BuffDefinition tier4Buff = system.PeekPendingResonanceStage().ToBuffDefinition();
            Assert.IsFalse(tier4Buff.AllowInStandardPool);
            Assert.IsTrue(tier4Buff.IsResonanceBuff);

            Assert.IsTrue(system.TryClaimPendingResonance(tier4Buff.BuffId, out BuffResonanceStageDefinition claimed4, out BuffDefinition granted4));
            Assert.AreEqual("collapse_tier4", claimed4.StageKey);
            Assert.AreEqual(tier4Buff.BuffId, granted4.BuffId);
            Assert.IsTrue(system.IsResonanceStageClaimed("collapse_tier4"));
            Assert.IsFalse(system.HasPendingResonanceChoices);

            // 共鸣 Buff 不得膨胀系列点数或 X/20 统计
            Assert.AreEqual(2, system.CountOwnedUniqueSeriesBuffs(BuffSeries.Collapse));
            Assert.AreEqual(4, BuffResonanceCalculator.CalculateSeriesPoints(system.ActiveBuffs)[BuffSeries.Collapse]);

            // 一次跨越 Collapse 8+12 与 OrbitShift 4 -> 队列应按顺序包含 3 项，且不重复触发已领取的 collapse_tier4
            Assert.IsTrue(system.TryGrantBuffDirect("t77_jump_dual", out _));
            Assert.AreEqual(3, system.PendingResonanceCount);

            var claimedKeys = new List<string>(3);
            while (system.HasPendingResonanceChoices)
            {
                BuffResonanceStageDefinition head = system.PeekPendingResonanceStage();
                Assert.IsTrue(system.TryClaimPendingResonance(head.BuffId, out BuffResonanceStageDefinition stage, out _));
                claimedKeys.Add(stage.StageKey);
            }

            CollectionAssert.AreEqual(
                new[] { "collapse_tier8", "collapse_tier12", "orbit_shift_tier4" },
                claimedKeys);
            Assert.AreEqual(4, system.ClaimedResonanceCount);
            Assert.AreEqual(0, system.EvaluateAndEnqueueNewResonances().Count, "已领取的共鸣阈值不得再次入队。");
        }

        [Test]
        public void T77_02_BuffChoiceCardView_DisplaysOwnedSeriesProgress_AndResonanceBadge()
        {
            BuffDefinition singleSeries = BuffDefinition.CreateSeriesBuff(
                "t77_ui_col",
                new[] { new BuffSeriesPoint(BuffSeries.Collapse, 1) },
                BuffTier.Star1,
                BuffSourceChannel.StandardPool,
                displayName: "引力凝滞",
                description: "造成【护盾-20】。");

            BuffDefinition dualSeries = BuffDefinition.CreateSeriesBuff(
                "t77_ui_dual",
                new[]
                {
                    new BuffSeriesPoint(BuffSeries.Collapse, 1),
                    new BuffSeriesPoint(BuffSeries.Corrosion, 1)
                },
                BuffTier.FusionEx,
                BuffSourceChannel.ShopFusion,
                sourceBuffIds: new[] { "t77_src_a", "t77_src_b" },
                displayName: "双系融合",
                description: "双系描述。");

            BuffDefinition resonance8 = BuffResonanceTierTable.GetStage(BuffSeries.Collapse, 8).ToBuffDefinition();

            int OwnedProvider(BuffSeries s)
            {
                if (s == BuffSeries.Collapse) return 3;
                if (s == BuffSeries.Corrosion) return 1;
                return 0;
            }

            GameObject cardGo = null;
            try
            {
                BuffChoiceCardView card = CreateCardHost(out cardGo, out Component badgeText);

                card.Bind(singleSeries, 0, null, OwnedProvider);
                string singleBadge = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("坍缩 (3/20)", singleBadge);
                StringAssert.Contains("1星", singleBadge);

                card.Bind(dualSeries, 0, null, OwnedProvider);
                string dualBadge = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("坍缩 (3/20) / 蚀变 (1/20)", dualBadge);
                StringAssert.Contains("融合 EX", dualBadge);

                card.Bind(resonance8, 0, null, OwnedProvider);
                string resBadge = ReadTmpProperty<string>(badgeText, "text");
                StringAssert.Contains("坍缩", resBadge);
                StringAssert.Contains("共鸣 · 8点", resBadge);
                Assert.AreEqual("共鸣 · 8点", card.DisplayedRarityBadge);
            }
            finally
            {
                DestroySafe(cardGo);
            }
        }

        [Test]
        public void T77_03_MainBattleView_SingleCardResonanceModal_CentersCard_AndHidesSkip()
        {
            GameObject rootGo = null;
            try
            {
                rootGo = new GameObject("T77_MainBattleView_Host", typeof(RectTransform), typeof(Canvas));
                MainBattleView view = rootGo.AddComponent<MainBattleView>();

                var panelDraftGo = new GameObject("Panel_BuffDraft", typeof(RectTransform));
                panelDraftGo.transform.SetParent(rootGo.transform, false);

                var cardsRootGo = new GameObject("CardsRoot", typeof(RectTransform));
                cardsRootGo.transform.SetParent(panelDraftGo.transform, false);

                BuffChoiceCardView card0 = CreateCardHost(out GameObject card0Go, out _);
                BuffChoiceCardView card1 = CreateCardHost(out GameObject card1Go, out _);
                card0Go.transform.SetParent(cardsRootGo.transform, false);
                card1Go.transform.SetParent(cardsRootGo.transform, false);
                card0Go.GetComponent<RectTransform>().anchoredPosition = new Vector2(-360f, 12f);
                card1Go.GetComponent<RectTransform>().anchoredPosition = new Vector2(360f, 12f);

                SetPrivateField(view, "panelBuffDraft", panelDraftGo);
                SetPrivateField(view, "buffChoiceCardsRoot", cardsRootGo);
                SetPrivateField(view, "buffChoiceCards", new[] { card0, card1 });

                BuffDefinition resBuff = BuffResonanceTierTable.GetStage(BuffSeries.Starfall, 4).ToBuffDefinition();

                view.ShowBuffDraftModal(
                    1,
                    new[] { resBuff },
                    _ => 0,
                    _ => 4,
                    allowSkip: false,
                    titleOverride: "系列共鸣 · 星雨 (4点)");

                Assert.IsTrue(panelDraftGo.activeSelf);
                Assert.IsTrue(card0Go.activeSelf);
                Assert.IsFalse(card1Go.activeSelf);
                Assert.AreEqual(0f, card0Go.GetComponent<RectTransform>().anchoredPosition.x, 0.01f, "单张共鸣卡应自动水平居中。");

                Button runtimeSkip = (Button)typeof(MainBattleView).GetField("_runtimeSkipBuffButton", PrivateInstance)?.GetValue(view);
                Assert.IsNotNull(runtimeSkip);
                Assert.IsFalse(runtimeSkip.gameObject.activeSelf, "单选项共鸣弹窗模式下应隐藏跳过按钮。");

                // 恢复 2 张以上普通选项时应还原原始坐标并重新显示跳过按钮
                BuffDefinition normal1 = BuffDefinition.CreateSeriesBuff(
                    "t77_n1", new[] { new BuffSeriesPoint(BuffSeries.Starfall, 1) }, BuffTier.Star1, BuffSourceChannel.StandardPool, displayName: "普通1");
                BuffDefinition normal2 = BuffDefinition.CreateSeriesBuff(
                    "t77_n2", new[] { new BuffSeriesPoint(BuffSeries.Bastion, 1) }, BuffTier.Star1, BuffSourceChannel.StandardPool, displayName: "普通2");

                view.ShowBuffDraftModal(1, new[] { normal1, normal2 }, _ => 0, _ => 1, allowSkip: true);
                Assert.AreEqual(-360f, card0Go.GetComponent<RectTransform>().anchoredPosition.x, 0.01f);
                Assert.IsTrue(runtimeSkip.gameObject.activeSelf);
            }
            finally
            {
                DestroySafe(rootGo);
            }
        }

        [Test]
        public void T77_04_AllEightSeriesIconPngAssets_ExistInResourcesArtBuffSeries()
        {
            string projectRoot = FindProjectRoot();
            string iconDir = Path.Combine(projectRoot, "Assets", "Resources", "Art", "BuffSeries");
            Assert.IsTrue(Directory.Exists(iconDir), $"Missing series icon directory: {iconDir}");

            string[] expectedFiles =
            {
                "icon_series_collapse.png",
                "icon_series_resonance.png",
                "icon_series_corrosion.png",
                "icon_series_frostmirror.png",
                "icon_series_bastion.png",
                "icon_series_twinstar.png",
                "icon_series_starfall.png",
                "icon_series_orbitshift.png"
            };

            for (int i = 0; i < expectedFiles.Length; i++)
            {
                string fullPath = Path.Combine(iconDir, expectedFiles[i]);
                Assert.IsTrue(File.Exists(fullPath), $"Missing converted PNG icon: {fullPath}");
                Assert.Greater(new FileInfo(fullPath).Length, 1024, $"Icon file appears unexpectedly empty: {fullPath}");
            }
        }

        private static BuffChoiceCardView CreateCardHost(out GameObject cardGo, out Component categoryBadgeText)
        {
            cardGo = new GameObject("T77_BuffChoiceCard_Host", typeof(RectTransform), typeof(Image), typeof(Button));
            cardGo.GetComponent<RectTransform>().sizeDelta = new Vector2(380f, 440f);
            categoryBadgeText = CreateTmpObject("CategoryBadge", cardGo.transform);
            Component descText = CreateTmpObject("Description", cardGo.transform);
            descText.GetComponent<RectTransform>().sizeDelta = new Vector2(332f, 132f);

            BuffChoiceCardView card = cardGo.AddComponent<BuffChoiceCardView>();
            SetPrivateField(card, "selectButton", cardGo.GetComponent<Button>());
            SetPrivateField(card, "categoryBadgeText", categoryBadgeText);
            SetPrivateField(card, "descriptionText", descText);
            return card;
        }

        private static Component CreateTmpObject(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "无法加载 TMPro.TextMeshProUGUI 类型。");

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent(tmpType);
        }

        private static T ReadTmpProperty<T>(Component target, string propertyName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(prop);
            return (T)prop.GetValue(target);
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

        private static string FindProjectRoot()
        {
            string current = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(current))
            {
                if (File.Exists(Path.Combine(current, "Assets", "Scripts", "StarGrid.Core.asmdef")))
                {
                    return current;
                }

                current = Directory.GetParent(current)?.FullName;
            }

            Assert.Fail("Could not locate project root.");
            return string.Empty;
        }
    }
}
