using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Buff;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.5 商店 / 事件 / 奖励 UI 交互升级 EditMode 验收测试：
    /// 1) 商店：ShopItemSlotData 默认/自定义库存；星尘充足白色可交互、不足红色不可交互；
    ///    UpdateCurrencyDisplay 联动刷新其余商品颜色；MarkItemPurchased 扣减库存、归零隐藏卡片且不可交互；
    /// 2) 事件：ShowOutcomeSequence 禁用选项并显示结果奖励横幅；多句结果对话首句显示“继续 &gt;”，
    ///    推进到末句恢复“LEAVE &gt;”，再次点击触发 ContinueRequested；
    /// 3) 奖励：无前置对话直接展示奖励卡；传入 introDialogue 或调用 ShowIntroDialogueBeforeRewards
    ///    先展示居中前置对话卡，逐句推进完毕后展开奖励卡片。
    /// </summary>
    [TestFixture]
    public class T265ShopEventRewardUiTests
    {
        private const string ContinueLabel = "继续 >";
        private const string LeaveLabel = "LEAVE >";

        // ==================================================================
        // 1. 商店 ShopPageView
        // ==================================================================

        [Test]
        public void ShopItemSlotData_ThreeArgDefaultsStockToOne_FourArgUsesCustomStock()
        {
            var defaultSlot = new ShopPageView.ShopItemSlotData("星尘强化包", 50, "默认库存商品");
            Assert.AreEqual(1, defaultSlot.Stock);
            Assert.AreEqual("星尘强化包", defaultSlot.Title);
            Assert.AreEqual(50, defaultSlot.Price);
            Assert.AreEqual("默认库存商品", defaultSlot.Description);

            var customSlot = new ShopPageView.ShopItemSlotData("星轨遗物箱", 90, "自定义库存", 4);
            Assert.AreEqual(4, customSlot.Stock);
            Assert.AreEqual("星轨遗物箱", customSlot.Title);
            Assert.AreEqual(90, customSlot.Price);
            Assert.AreEqual(0, new ShopPageView.ShopItemSlotData("零库存", 10, "x", 0).Stock);
            Assert.AreEqual(1, new ShopPageView.ShopItemSlotData("一库存", 10, "x", 1).Stock);
            Assert.AreEqual(0, new ShopPageView.ShopItemSlotData("负库存归零", 10, "x", -3).Stock);

            var nullTextSlot = new ShopPageView.ShopItemSlotData(null, 20, null);
            Assert.AreEqual(string.Empty, nullTextSlot.Title);
            Assert.AreEqual(string.Empty, nullTextSlot.Description);
            Assert.AreEqual(1, nullTextSlot.Stock);
        }

        [Test]
        public void ShopPageView_PriceColorAndInteractable_FollowCurrency_AndRefreshRemainingSlots()
        {
            GameObject host = null;
            try
            {
                ShopPageView view = CreateShopView(out host);
                var items = new[]
                {
                    new ShopPageView.ShopItemSlotData("低价商品", 50, "可负担"),
                    new ShopPageView.ShopItemSlotData("中价商品", 100, "边界前可负担"),
                    new ShopPageView.ShopItemSlotData("高价商品", 200, "初始不可负担")
                };

                view.RenderShop(1, 6, null, placeholderCurrency: 120, items: items);
                Assert.AreEqual(3, view.ItemSlotCount);
                StringAssert.Contains("120", view.CurrencyText);

                // 星尘 120：前两件可负担（白色可交互），第三件不可负担（红色不可交互）。
                AssertSlotAffordable(view, 0, true);
                AssertSlotAffordable(view, 1, true);
                AssertSlotAffordable(view, 2, false);

                // UpdateCurrencyDisplay 联动刷新其余商品颜色：降到 60 后仅第一件可负担。
                view.UpdateCurrencyDisplay(60);
                StringAssert.Contains("60", view.CurrencyText);
                AssertSlotAffordable(view, 0, true);
                AssertSlotAffordable(view, 1, false);
                AssertSlotAffordable(view, 2, false);

                // 降到 49：全部不可负担，全部红色且不可交互。
                view.UpdateCurrencyDisplay(49);
                AssertSlotAffordable(view, 0, false);
                AssertSlotAffordable(view, 1, false);
                AssertSlotAffordable(view, 2, false);

                // 升到 250：恢复全部白色可交互。
                view.UpdateCurrencyDisplay(250);
                AssertSlotAffordable(view, 0, true);
                AssertSlotAffordable(view, 1, true);
                AssertSlotAffordable(view, 2, true);

                // 边界值：恰好等于价格时可负担。
                view.UpdateCurrencyDisplay(100);
                AssertSlotAffordable(view, 0, true);
                AssertSlotAffordable(view, 1, true);
                AssertSlotAffordable(view, 2, false);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void ShopPageView_MarkItemPurchased_DecrementsStock_AndHidesCardAtZero()
        {
            GameObject host = null;
            try
            {
                ShopPageView view = CreateShopView(out host);
                var items = new[]
                {
                    new ShopPageView.ShopItemSlotData("多库存商品", 50, "库存 2", 2),
                    new ShopPageView.ShopItemSlotData("单库存商品", 60, "库存 1", 1)
                };

                view.RenderShop(1, 6, null, placeholderCurrency: 120, items: items);
                Assert.AreEqual(2, view.GetRemainingStock(0));
                Assert.AreEqual(1, view.GetRemainingStock(1));
                Assert.IsTrue(view.IsItemSlotVisible(0));
                Assert.IsTrue(view.IsItemSlotVisible(1));
                StringAssert.Contains("2", GetStockText(view, 0));

                // 第一次购买：库存 2 -> 1，卡片保持可见且仍可交互。
                view.MarkItemPurchased(0, "> 已购买第一件");
                Assert.AreEqual(1, view.GetRemainingStock(0));
                Assert.IsTrue(view.IsItemSlotVisible(0));
                Assert.IsTrue(view.TryGetItemButton(0, out Button slot0Button1));
                Assert.IsTrue(slot0Button1.interactable);
                StringAssert.Contains("1", GetStockText(view, 0));
                StringAssert.Contains("第一件", view.StatusText);

                // 第二次购买：库存 1 -> 0，卡片隐藏且按钮不可交互。
                view.MarkItemPurchased(0, "> 已购买第二件");
                Assert.AreEqual(0, view.GetRemainingStock(0));
                Assert.IsFalse(view.IsItemSlotVisible(0), "库存归零后商品卡必须隐藏。");
                Assert.IsTrue(view.TryGetItemButton(0, out Button slot0Button2));
                Assert.IsFalse(slot0Button2.interactable, "库存归零后商品按钮必须不可交互。");
                StringAssert.Contains("0", GetStockText(view, 0));

                // 其余槽位不受影响。
                Assert.AreEqual(1, view.GetRemainingStock(1));
                Assert.IsTrue(view.IsItemSlotVisible(1));

                // 已售罄槽位再次扣减不会出现负库存，也不会重新显示。
                view.MarkItemPurchased(0, "> 已售罄");
                Assert.AreEqual(0, view.GetRemainingStock(0));
                Assert.IsFalse(view.IsItemSlotVisible(0));

                // 单库存商品一次购买即隐藏。
                view.MarkItemPurchased(1, "> 已售罄");
                Assert.AreEqual(0, view.GetRemainingStock(1));
                Assert.IsFalse(view.IsItemSlotVisible(1));
                Assert.IsTrue(view.TryGetItemButton(1, out Button slot1Button));
                Assert.IsFalse(slot1Button.interactable);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 2. 事件 EventPageView
        // ==================================================================

        [Test]
        public void EventPageView_ShowOutcomeSequence_DisablesOptions_ShowsBanner_AndAdvancesDialogue()
        {
            GameObject host = null;
            try
            {
                EventPageView view = CreateEventView(out host);
                view.RenderEvent(2, 6, null, "恒星钟盘遗迹", "遗迹核心仍在闪烁。");
                Assert.AreEqual(3, view.OptionButtonCount);
                for (int i = 0; i < view.OptionButtonCount; i++)
                {
                    Assert.IsTrue(view.TryGetOptionButton(i, out Button option));
                    Assert.IsTrue(option.interactable, "渲染后选项应可交互。");
                }

                int continueRequested = 0;
                view.ContinueRequested += () => continueRequested++;

                view.ShowOutcomeSequence(
                    new[]
                    {
                        "> 第一句：恒星钟盘完成共振解码。",
                        "> 第二句：残存星御阵列同步了战术铭文。",
                        "> 第三句：编队星御完好，可以继续前进。"
                    },
                    "> 获得：战术强化记录（恒星钟盘解析完成）");

                // 选项全部禁用、奖励横幅显示、首句对话与“继续 >”按钮。
                for (int i = 0; i < view.OptionButtonCount; i++)
                {
                    Assert.IsTrue(view.TryGetOptionButton(i, out Button option));
                    Assert.IsFalse(option.interactable, "结果对话开始后选项必须禁用。");
                }

                Assert.IsTrue(view.IsShowingOutcomeSequence);
                Assert.IsTrue(view.IsOutcomeRewardBannerVisible, "传入奖励文本后结果横幅必须显示。");
                StringAssert.Contains("战术强化记录", view.OutcomeRewardBannerText);
                Assert.AreEqual("> 第一句：恒星钟盘完成共振解码。", view.EventBodyText);
                Assert.IsTrue(view.HasMoreOutcomeLines, "多句对话首句之后仍有后续句。");
                Assert.AreEqual(ContinueLabel, view.ContinueButtonText, "多句对话首句按钮应显示“继续 >”。");
                Assert.AreEqual(0, continueRequested);

                // 推进到第二句：仍有后续句，按钮保持“继续 >”。
                view.ContinueButton.onClick.Invoke();
                Assert.AreEqual("> 第二句：残存星御阵列同步了战术铭文。", view.EventBodyText);
                Assert.IsTrue(view.HasMoreOutcomeLines);
                Assert.AreEqual(ContinueLabel, view.ContinueButtonText);
                Assert.AreEqual(0, continueRequested, "推进对话时不得提前触发 ContinueRequested。");

                // 推进到末句：按钮恢复“LEAVE >”，但仍不触发离开。
                view.ContinueButton.onClick.Invoke();
                Assert.AreEqual("> 第三句：编队星御完好，可以继续前进。", view.EventBodyText);
                Assert.IsFalse(view.HasMoreOutcomeLines);
                Assert.AreEqual(LeaveLabel, view.ContinueButtonText, "到达末句后按钮应恢复“LEAVE >”。");
                Assert.AreEqual(0, continueRequested);

                // 末句再次点击：触发 ContinueRequested。
                view.ContinueButton.onClick.Invoke();
                Assert.AreEqual(1, continueRequested, "末句点击应触发 ContinueRequested。");
                Assert.AreEqual(LeaveLabel, view.ContinueButtonText);

                // 单句结果对话：首句即末句，按钮立即为“LEAVE >”，奖励横幅为空时隐藏。
                view.ShowOutcomeSequence(new[] { "> 单句结果。" });
                Assert.IsTrue(view.IsShowingOutcomeSequence);
                Assert.AreEqual("> 单句结果。", view.EventBodyText);
                Assert.IsFalse(view.HasMoreOutcomeLines);
                Assert.AreEqual(LeaveLabel, view.ContinueButtonText);
                Assert.IsFalse(view.IsOutcomeRewardBannerVisible, "未传奖励横幅时必须隐藏横幅。");
                Assert.AreEqual(string.Empty, view.OutcomeRewardBannerText);
                view.ContinueButton.onClick.Invoke();
                Assert.AreEqual(2, continueRequested);

                // 重新 RenderEvent 重置结果态与按钮文案。
                view.ShowOutcomeSequence(new[] { "> 甲。", "> 乙。" }, "> 奖励");
                view.RenderEvent(2, 6, null, "新事件", "新正文");
                Assert.IsFalse(view.IsShowingOutcomeSequence);
                Assert.IsFalse(view.IsOutcomeRewardBannerVisible);
                Assert.AreEqual(LeaveLabel, view.ContinueButtonText);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 3. 奖励 RewardPageView
        // ==================================================================

        [Test]
        public void RewardPageView_RenderWithoutIntro_ShowsRewardCardsDirectly()
        {
            GameObject host = null;
            try
            {
                RewardPageView view = CreateRewardView(out host);
                IReadOnlyList<BuffDefinition> choices = CreateBuffChoices();

                view.RenderRewards(3, 6, "星轨补给箱", choices);

                Assert.IsFalse(view.IsIntroDialogueActive, "未传前置对话时不得激活前置对话。");
                Assert.AreEqual(choices.Count, view.RenderedChoiceCount);
                Assert.AreEqual(3, view.RenderedChoiceCount);
                Assert.IsTrue(view.TryGetBuffButton(choices[0].BuffId, out Button firstButton));
                Assert.IsNotNull(firstButton);
                Assert.IsTrue(IsRewardsContentVisible(view), "无前置对话时应直接展示奖励卡片区域。");
                Assert.IsTrue(IsRewardListVisible(view));
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void RewardPageView_RenderWithIntroDialogue_ShowsIntroFirst_ThenClickRevealsRewards()
        {
            GameObject host = null;
            try
            {
                RewardPageView view = CreateRewardView(out host);
                IReadOnlyList<BuffDefinition> choices = CreateBuffChoices();
                const string intro = "检测到残存信标补给信号……恒星钟盘已锁定漂浮于星轨间的星尘与祝福核心。";

                view.RenderRewards(3, 6, "星轨补给箱", choices, introDialogue: intro);

                Assert.IsTrue(view.IsIntroDialogueActive, "传入 introDialogue 时应先展示前置对话卡。");
                Assert.AreEqual(intro, view.IntroDialogueText);
                Assert.IsNotNull(view.IntroContinueButton);
                Assert.AreEqual(choices.Count, view.RenderedChoiceCount);
                Assert.IsFalse(IsRewardsContentVisible(view), "前置对话激活期间应折叠奖励卡片区域。");
                Assert.IsFalse(IsRewardListVisible(view));

                view.IntroContinueButton.onClick.Invoke();

                Assert.IsFalse(view.IsIntroDialogueActive, "单句前置对话点击继续后应关闭。");
                Assert.IsTrue(IsRewardsContentVisible(view), "前置对话结束后应展开奖励卡片区域。");
                Assert.IsTrue(IsRewardListVisible(view));
                Assert.AreEqual(choices.Count, view.RenderedChoiceCount);
                Assert.IsTrue(view.TryGetBuffButton(choices[0].BuffId, out Button button));
                Assert.IsNotNull(button);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void RewardPageView_ShowIntroDialogueBeforeRewards_MultiLineAdvances_ThenRevealsRewards()
        {
            GameObject host = null;
            try
            {
                RewardPageView view = CreateRewardView(out host);
                IReadOnlyList<BuffDefinition> choices = CreateBuffChoices();
                view.RenderRewards(3, 6, "星轨补给箱", choices);
                Assert.IsFalse(view.IsIntroDialogueActive);
                Assert.IsTrue(IsRewardsContentVisible(view));

                int completed = 0;
                view.ShowIntroDialogueBeforeRewards(
                    "星轨补给讯号",
                    new[] { "> 第一句：检测到星轨补给信号。", "> 第二句：确认祝福核心完好。", "> 第三句：准备展开补给。" },
                    () => completed++);

                Assert.IsTrue(view.IsIntroDialogueActive);
                Assert.AreEqual("> 第一句：检测到星轨补给信号。", view.IntroDialogueText);
                Assert.IsFalse(IsRewardsContentVisible(view), "前置对话期间应隐藏奖励卡片。");
                Assert.IsFalse(IsRewardListVisible(view));

                // 点击一次推进到第二句：仍在前置对话中，不触发完成回调。
                view.IntroContinueButton.onClick.Invoke();
                Assert.IsTrue(view.IsIntroDialogueActive);
                Assert.AreEqual("> 第二句：确认祝福核心完好。", view.IntroDialogueText);
                Assert.IsFalse(IsRewardsContentVisible(view));
                Assert.AreEqual(0, completed);

                // 第二次推进到第三句。
                view.IntroContinueButton.onClick.Invoke();
                Assert.IsTrue(view.IsIntroDialogueActive);
                Assert.AreEqual("> 第三句：准备展开补给。", view.IntroDialogueText);
                Assert.IsFalse(IsRewardsContentVisible(view));
                Assert.AreEqual(0, completed);

                // 第三次推进结束：关闭前置对话、触发回调并展开奖励卡片。
                view.IntroContinueButton.onClick.Invoke();
                Assert.IsFalse(view.IsIntroDialogueActive);
                Assert.AreEqual(1, completed);
                Assert.IsTrue(IsRewardsContentVisible(view), "前置对话推进完毕后应展开奖励卡片。");
                Assert.IsTrue(IsRewardListVisible(view));
                Assert.AreEqual(choices.Count, view.RenderedChoiceCount);

                // 空对话列表：直接完成回调并保持奖励卡片可见。
                int emptyCompleted = 0;
                view.ShowIntroDialogueBeforeRewards("空对话", new string[0], () => emptyCompleted++);
                Assert.IsFalse(view.IsIntroDialogueActive);
                Assert.AreEqual(1, emptyCompleted);
                Assert.IsTrue(IsRewardsContentVisible(view));

                // null 对话列表同样安全处理。
                int nullCompleted = 0;
                view.ShowIntroDialogueBeforeRewards("空对话", null, () => nullCompleted++);
                Assert.IsFalse(view.IsIntroDialogueActive);
                Assert.AreEqual(1, nullCompleted);
                Assert.IsTrue(IsRewardsContentVisible(view));
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        private static ShopPageView CreateShopView(out GameObject host)
        {
            host = new GameObject("T265_ShopPageView_TestHost", typeof(RectTransform));
            return host.AddComponent<ShopPageView>();
        }

        private static EventPageView CreateEventView(out GameObject host)
        {
            host = new GameObject("T265_EventPageView_TestHost", typeof(RectTransform));
            return host.AddComponent<EventPageView>();
        }

        private static RewardPageView CreateRewardView(out GameObject host)
        {
            host = new GameObject("T265_RewardPageView_TestHost", typeof(RectTransform));
            return host.AddComponent<RewardPageView>();
        }

        private static IReadOnlyList<BuffDefinition> CreateBuffChoices()
        {
            IReadOnlyList<BuffDefinition> pool = BuffCatalog.CreateDefaultPool();
            Assert.GreaterOrEqual(pool.Count, 3);
            return new List<BuffDefinition> { pool[0], pool[1], pool[2] };
        }

        private static void AssertSlotAffordable(ShopPageView view, int slotIndex, bool expectedAffordable)
        {
            Assert.IsTrue(view.TryGetItemButton(slotIndex, out Button button), "缺少商品按钮：" + slotIndex);
            Assert.AreEqual(expectedAffordable, button.interactable,
                $"槽位 {slotIndex} 交互状态不正确（可负担={expectedAffordable}）。");

            Color priceColor = GetPriceColor(view, slotIndex);
            Color expectedColor = expectedAffordable
                ? ShopPageView.AffordablePriceColor
                : ShopPageView.UnaffordablePriceColor;
            AssertColorEqual(expectedColor, priceColor,
                $"槽位 {slotIndex} 价格颜色不正确（可负担={expectedAffordable}）。");
        }

        private static Color GetPriceColor(ShopPageView view, int slotIndex)
        {
            MethodInfo method = typeof(ShopPageView).GetMethod(
                "TryGetItemPriceText",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(method, "未找到 TryGetItemPriceText。");
            object[] args = { slotIndex, null };
            Assert.IsTrue((bool)method.Invoke(view, args), "缺少价格文本：" + slotIndex);
            return ReadColorProperty(args[1]);
        }

        private static string GetStockText(ShopPageView view, int slotIndex)
        {
            MethodInfo method = typeof(ShopPageView).GetMethod(
                "TryGetItemStockText",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(method, "未找到 TryGetItemStockText。");
            object[] args = { slotIndex, null };
            Assert.IsTrue((bool)method.Invoke(view, args), "缺少库存文本：" + slotIndex);
            return ReadTextProperty(args[1]);
        }

        private static Color ReadColorProperty(object tmpText)
        {
            Assert.IsNotNull(tmpText);
            PropertyInfo colorProperty = tmpText.GetType().GetProperty("color", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(colorProperty, "TMP 文本缺少 color 属性。");
            return (Color)colorProperty.GetValue(tmpText, null);
        }

        private static string ReadTextProperty(object tmpText)
        {
            Assert.IsNotNull(tmpText);
            PropertyInfo textProperty = tmpText.GetType().GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(textProperty, "TMP 文本缺少 text 属性。");
            return (string)textProperty.GetValue(tmpText, null);
        }

        private static void AssertColorEqual(Color expected, Color actual, string message)
        {
            Assert.AreEqual(expected.r, actual.r, 1e-4f, message);
            Assert.AreEqual(expected.g, actual.g, 1e-4f, message);
            Assert.AreEqual(expected.b, actual.b, 1e-4f, message);
            Assert.AreEqual(expected.a, actual.a, 1e-4f, message);
        }

        private static bool IsRewardsContentVisible(RewardPageView view)
        {
            RectTransform cardsContainer = GetPrivateField<RectTransform>(view, "cardsContainer");
            return cardsContainer != null && cardsContainer.gameObject.activeSelf;
        }

        private static bool IsRewardListVisible(RewardPageView view)
        {
            GameObject listRoot = GetPrivateField<GameObject>(view, "_rewardListPanelRoot");
            return listRoot != null && listRoot.activeSelf;
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "缺少私有字段：" + fieldName);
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
