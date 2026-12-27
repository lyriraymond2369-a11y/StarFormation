using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Buff;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T32.2 左右 Buff 栏 &amp; 选 Buff 卡片关键词弹窗打通 + 离开立即消失根治 EditMode 验收测试：
    /// 1) 左右 Buff 栏文本生成带 &lt;link=&gt; 的富文本且挂载悬停中继，并保持 richText / raycastTarget 开启；
    /// 2) _runtimeBuffKeywordPopup 显示与再次 BindToken 后均不阻挡射线（Graphic.raycastTarget == false 且 CanvasGroup.blocksRaycasts == false）；
    /// 3) 鼠标移出关键词链接 / 宿主文本失活 / 触发 KeywordTokenHoverExited / 关闭面板与 OnDisable 后，IsFloatingKeywordPopupVisible 立即变为 false；
    /// 4) BuffChoiceCardView 悬停中继使用绑定时的 KeywordCatalog 并实现 IPointerEnterHandler。
    /// </summary>
    [TestFixture]
    public sealed class T322KeywordPopupHoverTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void SideBuffBars_RenderKeywordLinks_AndMountHoverRelays_WithRaycastEnabled()
        {
            GameObject canvasGo = null;
            try
            {
                MainBattleView view = CreateMainBattleViewHost(
                    out canvasGo,
                    out Component playerBuffText,
                    out Component enemyBuffText,
                    out Component playerRelicText,
                    out BuffChoiceCardView _,
                    out Component _);

                var testBuff = new BuffDefinition(
                    "t322_player_buff",
                    "星盾共鸣",
                    BuffEffectType.GlobalAttackFlat,
                    5,
                    "开场获得【护盾-50】，并使目标获得【受伤提升-20】。");

                view.UpdatePlayerBuffBar(new[] { testBuff });
                view.UpdateEnemyBuffBar(new[]
                {
                    "Boss 阶段二：获得【护盾-200】与【伤害提升-25】"
                });

                string playerRendered = ReadTmpProperty<string>(playerBuffText, "text");
                string enemyRendered = ReadTmpProperty<string>(enemyBuffText, "text");

                StringAssert.Contains("<link=\"kw_", playerRendered, "左侧我方 Buff 栏应生成关键词 <link> 标签。");
                StringAssert.Contains("<link=\"kw_", enemyRendered, "右侧敌方 Buff 栏应生成关键词 <link> 标签。");
                Assert.IsFalse(playerRendered.Contains("\u25B6"), "左侧我方 Buff 栏不得包含禁用字符 U+25B6。");
                Assert.IsFalse(enemyRendered.Contains("\u25B6"), "右侧敌方 Buff 栏不得包含禁用字符 U+25B6。");

                Assert.IsTrue(ReadTmpProperty<bool>(playerBuffText, "richText"), "playerBuffListText.richText 应为 true。");
                Assert.IsTrue(ReadTmpProperty<bool>(enemyBuffText, "richText"), "enemyBuffListText.richText 应为 true。");
                Assert.IsTrue(((Graphic)playerBuffText).raycastTarget, "playerBuffListText.raycastTarget 应为 true。");
                Assert.IsTrue(((Graphic)enemyBuffText).raycastTarget, "enemyBuffListText.raycastTarget 应为 true。");
                Assert.IsTrue(((Graphic)playerRelicText).raycastTarget, "playerRelicListText.raycastTarget 应为 true。");

                MonoBehaviour playerRelay = FindRelayByTypeName(playerBuffText.gameObject, "StageRulesLinkHoverRelay");
                MonoBehaviour enemyRelay = FindRelayByTypeName(enemyBuffText.gameObject, "StageRulesLinkHoverRelay");
                Assert.IsNotNull(playerRelay, "playerBuffListText 应挂载 StageRulesLinkHoverRelay。");
                Assert.IsNotNull(enemyRelay, "enemyBuffListText 应挂载 StageRulesLinkHoverRelay。");
                Assert.AreSame(playerBuffText, GetPrivateField<object>(playerRelay, "_targetText"));
                Assert.AreSame(enemyBuffText, GetPrivateField<object>(enemyRelay, "_targetText"));
            }
            finally
            {
                DestroySafe(canvasGo);
            }
        }

        [Test]
        public void FloatingKeywordPopup_DoesNotBlockRaycasts_AfterBindToken_WhileDefaultCardRemainsInteractive()
        {
            GameObject canvasGo = null;
            GameObject defaultCardHost = null;
            try
            {
                MainBattleView view = CreateMainBattleViewHost(
                    out canvasGo,
                    out Component playerBuffText,
                    out Component _,
                    out Component _,
                    out BuffChoiceCardView _,
                    out Component _);

                InvokeShowKeywordLinkPopup(view, playerBuffText, null, KeywordCatalog.Default, "【护盾-50】", new Vector2(200f, 200f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible, "悬停有效关键词后浮窗应显示。");

                KeywordTooltipCardView popup = GetPrivateField<KeywordTooltipCardView>(view, "_runtimeBuffKeywordPopup");
                Assert.IsNotNull(popup, "应创建 _runtimeBuffKeywordPopup。");
                AssertPopupIsNonBlocking(popup);

                // 再次切换绑定另一关键词，确保 BindToken -> ApplyReadabilityStyle 不会重新开启射线拦截
                InvokeShowKeywordLinkPopup(view, playerBuffText, null, KeywordCatalog.Default, "【受伤提升-40】", new Vector2(240f, 220f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible, "切换关键词后浮窗应保持可见。");
                AssertPopupIsNonBlocking(popup);

                // 默认模式下的 KeywordTooltipCardView（角色信息页/敌人详情页使用）保持可交互基线不受影响
                defaultCardHost = new GameObject("T322_DefaultCardHost", typeof(RectTransform));
                MethodInfo createFallback = typeof(KeywordTooltipCardView).GetMethod(
                    "CreateRuntimeFallbackCard",
                    BindingFlags.Public | BindingFlags.Static);
                Assert.IsNotNull(createFallback, "KeywordTooltipCardView 缺少 CreateRuntimeFallbackCard 方法。");
                KeywordTooltipCardView defaultCard = (KeywordTooltipCardView)createFallback.Invoke(
                    null,
                    new object[] { defaultCardHost.transform, null, "DefaultInteractiveCard" });
                Assert.IsTrue(KeywordCatalog.Default.TryGetById("kw_shield", out KeywordDefinition shieldDef));
                defaultCard.Bind(shieldDef);
                Image defaultBg = defaultCard.GetComponent<Image>();
                Assert.IsNotNull(defaultBg);
                Assert.IsTrue(defaultBg.raycastTarget, "默认交互模式下的词条说明卡背景仍应保持 raycastTarget == true。");

                // 切入只读悬停模式后，卡片自身必须关闭所有射线拦截（不依赖调用方补丁）
                defaultCard.SetNonInteractiveTooltipMode(true);
                AssertPopupIsNonBlocking(defaultCard);
            }
            finally
            {
                DestroySafe(defaultCardHost);
                DestroySafe(canvasGo);
            }
        }

        [Test]
        public void FloatingKeywordPopup_HidesImmediately_OnHoverExit_HostDeactivated_OrPointerLeavesLink()
        {
            GameObject canvasGo = null;
            try
            {
                MainBattleView view = CreateMainBattleViewHost(
                    out canvasGo,
                    out Component playerBuffText,
                    out Component enemyBuffText,
                    out Component _,
                    out BuffChoiceCardView buffCard,
                    out Component buffCardDescText);

                var testBuff = new BuffDefinition(
                    "t322_draft_buff",
                    "锋芒觉醒",
                    BuffEffectType.GlobalAttackFlat,
                    6,
                    "战斗开始时附加【护盾-80】与【伤害提升-15】。");
                buffCard.Bind(testBuff, 0);
                view.UpdatePlayerBuffBar(new[] { testBuff });
                view.UpdateEnemyBuffBar(new[] { "敌方首领：获得【护盾-120】" });

                // 1) 通过 BuffChoiceCardView 触发悬停与移出事件：移出后立即隐藏
                InvokePrivateMethod(buffCard, "HandleKeywordLinkHovered", "【护盾-80】", new Vector2(180f, 180f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible, "Buff 卡片触发 KeywordTokenHovered 后弹窗应显示。");
                InvokePrivateMethod(buffCard, "HandleKeywordLinkExited");
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "触发 KeywordTokenHoverExited 后弹窗应立即隐藏。");

                // 2) 宿主文本失活后，帧末复检立即隐藏
                InvokeShowKeywordLinkPopup(view, playerBuffText, null, KeywordCatalog.Default, "【护盾-80】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible);
                playerBuffText.gameObject.SetActive(false);
                InvokeValidateActiveKeywordPopupHover(view, new Vector2(160f, 160f));
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "宿主文本失活后弹窗应立即隐藏。");
                playerBuffText.gameObject.SetActive(true);

                // 3) 鼠标移出关键词链接（传入远离文本的指针坐标）后，帧末复检立即隐藏并重置 Relay 状态
                MonoBehaviour enemyRelay = FindRelayByTypeName(enemyBuffText.gameObject, "StageRulesLinkHoverRelay");
                Assert.IsNotNull(enemyRelay);
                SetPrivateField(enemyRelay, "_activeTokenText", "【护盾-120】");
                Action resetEnemyRelaySilent = () => InvokePrivateMethod(enemyRelay, "ResetStateSilent");
                InvokeShowKeywordLinkPopup(view, enemyBuffText, resetEnemyRelaySilent, KeywordCatalog.Default, "【护盾-120】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible);

                InvokeValidateActiveKeywordPopupHover(view, new Vector2(-9999f, -9999f));
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "指针移出关键词链接后弹窗应立即隐藏。");
                Assert.IsNull(GetPrivateField<string>(enemyRelay, "_activeTokenText"), "指针移出后应同步重置对应 Relay 状态。");

                // 4) 关闭选 Buff 面板 / 切换页面 / OnDisable 均立即隐藏
                InvokeShowKeywordLinkPopup(view, buffCardDescText, null, KeywordCatalog.Default, "【护盾-80】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible);
                view.HideBuffDraftModal();
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "HideBuffDraftModal 应立即隐藏浮窗。");

                InvokeShowKeywordLinkPopup(view, enemyBuffText, null, KeywordCatalog.Default, "【护盾-120】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible);
                view.SetBattleSceneHudVisible(false);
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "切换页面隐藏战斗 HUD 时应立即隐藏浮窗。");

                InvokeShowKeywordLinkPopup(view, enemyBuffText, null, KeywordCatalog.Default, "【护盾-120】", new Vector2(160f, 160f));
                Assert.IsTrue(view.IsFloatingKeywordPopupVisible);
                InvokePrivateMethod(view, "OnDisable");
                Assert.IsFalse(view.IsFloatingKeywordPopupVisible, "OnDisable 时应立即隐藏浮窗。");
            }
            finally
            {
                DestroySafe(canvasGo);
            }
        }

        [Test]
        public void BuffChoiceCardView_RelayUsesBoundCatalog_AndImplementsPointerEnterHandler()
        {
            GameObject host = null;
            try
            {
                host = new GameObject("T322_BuffChoiceCardHost", typeof(RectTransform));
                BuffChoiceCardView card = host.AddComponent<BuffChoiceCardView>();
                Component descText = CreateTmpText("Description", host.transform);
                SetPrivateField(card, "descriptionText", descText);

                var customKeyword = new KeywordDefinition(
                    "kw_t322_custom_probe",
                    "星轨测试",
                    KeywordCategory.Special,
                    shortDescription: "仅用于验证自定义目录透传。",
                    isStackable: false,
                    valueDescriptionTemplate: "触发 {0} 层星轨测试。");
                var customCatalog = new KeywordCatalog(new[] { customKeyword });
                var customParser = new KeywordTextParser(customCatalog);
                var customBuff = new BuffDefinition(
                    "t322_custom_buff",
                    "星轨验证",
                    BuffEffectType.GlobalAttackFlat,
                    1,
                    "开场触发【星轨测试-3】。");

                card.Bind(customBuff, 0, customParser);

                StringAssert.Contains("<link=\"kw_t322_custom_probe:3\">", card.DisplayedDescription);
                Assert.IsTrue(ReadTmpProperty<bool>(descText, "richText"));
                Assert.IsTrue(((Graphic)descText).raycastTarget);

                MonoBehaviour relay = FindRelayByTypeName(descText.gameObject, "BuffDescriptionLinkRelay");
                Assert.IsNotNull(relay, "BuffChoiceCardView 描述文本应挂载 BuffDescriptionLinkRelay。");
                Assert.IsTrue(relay is IPointerEnterHandler, "BuffDescriptionLinkRelay 应实现 IPointerEnterHandler。");
                Assert.IsTrue(relay is IPointerMoveHandler, "BuffDescriptionLinkRelay 应实现 IPointerMoveHandler。");
                Assert.IsTrue(relay is IPointerExitHandler, "BuffDescriptionLinkRelay 应实现 IPointerExitHandler。");

                Func<KeywordCatalog> catalogProvider = GetPrivateField<Func<KeywordCatalog>>(relay, "_catalogProvider");
                Assert.IsNotNull(catalogProvider, "BuffDescriptionLinkRelay 应绑定 _catalogProvider。");
                Assert.AreSame(customCatalog, catalogProvider(), "BuffDescriptionLinkRelay 应使用 Bind 时传入的 KeywordCatalog。");
            }
            finally
            {
                DestroySafe(host);
            }
        }

        private static MainBattleView CreateMainBattleViewHost(
            out GameObject canvasGo,
            out Component playerBuffText,
            out Component enemyBuffText,
            out Component playerRelicText,
            out BuffChoiceCardView buffCard,
            out Component buffCardDescText)
        {
            canvasGo = new GameObject("T322_Canvas", typeof(RectTransform), typeof(Canvas));
            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            GameObject viewGo = new GameObject("MainBattleViewHost", typeof(RectTransform));
            viewGo.transform.SetParent(canvasGo.transform, false);
            MainBattleView view = viewGo.AddComponent<MainBattleView>();

            playerBuffText = CreateTmpText("PlayerBuffListText", viewGo.transform);
            enemyBuffText = CreateTmpText("EnemyBuffListText", viewGo.transform);
            playerRelicText = CreateTmpText("PlayerRelicListText", viewGo.transform);

            GameObject panelBuffDraft = new GameObject("Panel_BuffDraft", typeof(RectTransform));
            panelBuffDraft.transform.SetParent(viewGo.transform, false);

            GameObject cardGo = new GameObject("BuffChoiceCard_0", typeof(RectTransform));
            cardGo.transform.SetParent(panelBuffDraft.transform, false);
            buffCard = cardGo.AddComponent<BuffChoiceCardView>();
            buffCardDescText = CreateTmpText("CardDescription", cardGo.transform);
            SetPrivateField(buffCard, "descriptionText", buffCardDescText);

            SetPrivateField(view, "playerBuffListText", playerBuffText);
            SetPrivateField(view, "enemyBuffListText", enemyBuffText);
            SetPrivateField(view, "playerRelicListText", playerRelicText);
            SetPrivateField(view, "panelBuffDraft", panelBuffDraft);
            SetPrivateField(view, "buffChoiceCards", new[] { buffCard });

            view.InitializeIfNeeded();
            return view;
        }

        private static void AssertPopupIsNonBlocking(KeywordTooltipCardView popup)
        {
            CanvasGroup cg = popup.GetComponent<CanvasGroup>();
            Assert.IsNotNull(cg, "只读词条浮窗应具备 CanvasGroup。");
            Assert.IsFalse(cg.blocksRaycasts, "只读词条浮窗 CanvasGroup.blocksRaycasts 必须为 false。");
            Assert.IsFalse(cg.interactable, "只读词条浮窗 CanvasGroup.interactable 必须为 false。");

            Graphic[] graphics = popup.GetComponentsInChildren<Graphic>(true);
            Assert.Greater(graphics.Length, 0, "只读词条浮窗应包含至少一个 Graphic。");
            for (int i = 0; i < graphics.Length; i++)
            {
                Assert.IsFalse(
                    graphics[i].raycastTarget,
                    $"只读词条浮窗子级 Graphic[{graphics[i].gameObject.name}] 不得拦截射线。");
            }
        }

        private static void InvokeShowKeywordLinkPopup(
            MainBattleView view,
            Component hostText,
            Action resetSourceSilent,
            KeywordCatalog catalog,
            string tokenText,
            Vector2 screenPosition)
        {
            MethodInfo method = typeof(MainBattleView).GetMethod("ShowKeywordLinkPopup", PrivateInstance);
            Assert.IsNotNull(method, "MainBattleView 缺少 ShowKeywordLinkPopup 方法。");
            method.Invoke(view, new object[] { hostText, resetSourceSilent, catalog, tokenText, screenPosition });
        }

        private static void InvokeValidateActiveKeywordPopupHover(MainBattleView view, Vector2? pointerOverride)
        {
            MethodInfo method = typeof(MainBattleView).GetMethod("ValidateActiveKeywordPopupHover", PrivateInstance);
            Assert.IsNotNull(method, "MainBattleView 缺少 ValidateActiveKeywordPopupHover 方法。");
            method.Invoke(view, new object[] { pointerOverride });
        }

        private static Component CreateTmpText(string name, Transform parent)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI 必须在编辑器中可用。");
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent(tmpType);
        }

        private static MonoBehaviour FindRelayByTypeName(GameObject target, string typeName)
        {
            MonoBehaviour[] behaviours = target.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] != null && StringComparer.Ordinal.Equals(behaviours[i].GetType().Name, typeName))
                {
                    return behaviours[i];
                }
            }

            return null;
        }

        private static T ReadTmpProperty<T>(Component target, string propertyName)
        {
            PropertyInfo prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(prop, $"Missing property {propertyName} on {target.GetType().Name}");
            return (T)prop.GetValue(target, null);
        }

        private static void InvokePrivateMethod(object target, string methodName, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"Missing private method {methodName} on {target.GetType().Name}");
            method.Invoke(target, args);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field {fieldName} on {target.GetType().Name}");
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Missing private field {fieldName} on {target.GetType().Name}");
            object value = field.GetValue(target);
            return value == null ? default : (T)value;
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
