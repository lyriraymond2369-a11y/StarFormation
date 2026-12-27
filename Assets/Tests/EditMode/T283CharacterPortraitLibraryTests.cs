using System;
using System.Collections.Generic;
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
    /// T28.3 角色立绘/头像索引加载闭环（基于 CharacterPortraitCatalog）EditMode 验收测试：
    /// 1) 注入内存 CharacterPortraitCatalog 验证 LoadAvatar / LoadPortrait 命中、缓存与互相回退；
    /// 2) 未知 ID / 空串 / 含 '.' 名称返回 null，二次调用走缓存且不抛异常；
    /// 3) UnitSlotView 绑定寂灭·时空（不显式传 Sprite）自动显示 avatarSprite 且 preserveAspect == true；
    /// 4) UnitSlotView 绑定无立绘单位时保持 roleLabelText 显示、portraitImage 隐藏（敌我通用）。
    /// </summary>
    [TestFixture]
    public class T283CharacterPortraitLibraryTests
    {
        private const string SpacetimeUnitId = "寂灭_时空";
        private const string AvatarOnlyUnitId = "T283_AVATAR_ONLY";
        private const string PortraitOnlyUnitId = "T283_PORTRAIT_ONLY";

        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
        private CharacterPortraitCatalog _testCatalog;
        private Sprite _spacetimeAvatarSprite;
        private Sprite _spacetimePortraitSprite;
        private Sprite _avatarOnlySprite;
        private Sprite _portraitOnlySprite;

        [SetUp]
        public void SetUp()
        {
            CharacterPortraitLibrary.SetCatalogOverrideForTests(null);
            CharacterPortraitLibrary.ClearCache();

            _spacetimeAvatarSprite = CreateRuntimeSprite("SpacetimeAvatar");
            _spacetimePortraitSprite = CreateRuntimeSprite("SpacetimePortrait");
            _avatarOnlySprite = CreateRuntimeSprite("AvatarOnly");
            _portraitOnlySprite = CreateRuntimeSprite("PortraitOnly");

            _testCatalog = ScriptableObject.CreateInstance<CharacterPortraitCatalog>();
            _createdObjects.Add(_testCatalog);
            _testCatalog.SetEntries(new[]
            {
                new CharacterPortraitCatalog.Entry
                {
                    unitId = SpacetimeUnitId,
                    avatarSprite = _spacetimeAvatarSprite,
                    portraitSprite = _spacetimePortraitSprite
                },
                new CharacterPortraitCatalog.Entry
                {
                    unitId = AvatarOnlyUnitId,
                    avatarSprite = _avatarOnlySprite,
                    portraitSprite = null
                },
                new CharacterPortraitCatalog.Entry
                {
                    unitId = PortraitOnlyUnitId,
                    avatarSprite = null,
                    portraitSprite = _portraitOnlySprite
                }
            });

            CharacterPortraitLibrary.SetCatalogOverrideForTests(_testCatalog);
        }

        [TearDown]
        public void TearDown()
        {
            CharacterPortraitLibrary.SetCatalogOverrideForTests(null);
            CharacterPortraitLibrary.ClearCache();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                DestroySafe(_createdObjects[i]);
            }

            _createdObjects.Clear();
            _testCatalog = null;
            _spacetimeAvatarSprite = null;
            _spacetimePortraitSprite = null;
            _avatarOnlySprite = null;
            _portraitOnlySprite = null;
        }

        // ==================================================================
        // 1. Catalog 查表命中、缓存与 Avatar/Portrait 互相回退
        // ==================================================================

        [Test]
        public void LoadAvatarAndPortrait_CatalogEntries_HitsAndFallsBackProperly()
        {
            Sprite avatar = CharacterPortraitLibrary.LoadAvatar(SpacetimeUnitId);
            Sprite portrait = CharacterPortraitLibrary.LoadPortrait(SpacetimeUnitId);

            Assert.AreSame(_spacetimeAvatarSprite, avatar);
            Assert.AreSame(_spacetimePortraitSprite, portrait);

            // 二次调用命中缓存并返回同一 Sprite 引用
            Assert.AreSame(avatar, CharacterPortraitLibrary.LoadAvatar(SpacetimeUnitId));
            Assert.AreSame(portrait, CharacterPortraitLibrary.LoadPortrait(SpacetimeUnitId));

            // 仅配置 avatar 时，LoadPortrait 回退至 avatar
            Assert.AreSame(_avatarOnlySprite, CharacterPortraitLibrary.LoadAvatar(AvatarOnlyUnitId));
            Assert.AreSame(_avatarOnlySprite, CharacterPortraitLibrary.LoadPortrait(AvatarOnlyUnitId));

            // 仅配置 portrait 时，LoadAvatar 回退至 portrait
            Assert.AreSame(_portraitOnlySprite, CharacterPortraitLibrary.LoadPortrait(PortraitOnlyUnitId));
            Assert.AreSame(_portraitOnlySprite, CharacterPortraitLibrary.LoadAvatar(PortraitOnlyUnitId));
        }

        // ==================================================================
        // 2. 未知 ID / 空串 / 含 '.' 字符返回 null，二次调用走缓存不报错
        // ==================================================================

        [Test]
        public void LoadAvatarAndPortrait_UnknownOrInvalidIds_ReturnsNullAndCachesSafely()
        {
            const string unknownId = "T283_UNKNOWN_UNIT_DOES_NOT_EXIST";
            const string dottedName = "寂灭.时空";

            Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(unknownId));
            Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(unknownId));

            Assert.IsNull(CharacterPortraitLibrary.LoadPortrait(unknownId));
            Assert.IsNull(CharacterPortraitLibrary.LoadPortrait(unknownId));

            Assert.DoesNotThrow(() =>
            {
                Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(null));
                Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(string.Empty));
                Assert.IsNull(CharacterPortraitLibrary.LoadAvatar("   "));
                Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(dottedName));
                Assert.IsNull(CharacterPortraitLibrary.LoadPortrait(null));
                Assert.IsNull(CharacterPortraitLibrary.LoadPortrait(string.Empty));
                Assert.IsNull(CharacterPortraitLibrary.LoadPortrait("   "));
                Assert.IsNull(CharacterPortraitLibrary.LoadPortrait(dottedName));
            });

            Assert.DoesNotThrow(CharacterPortraitLibrary.ClearCache);
            Assert.IsNull(CharacterPortraitLibrary.LoadAvatar(unknownId));
            Assert.AreSame(_spacetimeAvatarSprite, CharacterPortraitLibrary.LoadAvatar(SpacetimeUnitId));
        }

        // ==================================================================
        // 3. UnitSlotView 绑定寂灭·时空（不传 Sprite）自动显示 avatarSprite 且 preserveAspect == true
        // ==================================================================

        [Test]
        public void UnitSlotView_BindSpacetimeWithoutSprite_AutoLoadsAvatarWithPreserveAspect()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateUnitSlotViewWithWidgets(out root, out Image portraitImg, out Component roleLabel);
                portraitImg.preserveAspect = false;

                CharacterBase spacetimeUnit = CreateUnit(SpacetimeUnitId, TeamSide.Player, RoleType.DPS);
                Assert.AreEqual(SpacetimeUnitId, UnitSlotView.ResolveUnitPortraitKey(spacetimeUnit));

                slot.BindUnit(spacetimeUnit);

                Assert.AreSame(
                    _spacetimeAvatarSprite,
                    portraitImg.sprite,
                    "UnitSlotView 绑定 '寂灭_时空' 后应自动从 CharacterPortraitCatalog 加载对应 avatarSprite。");
                Assert.IsTrue(portraitImg.gameObject.activeSelf, "有头像时 portraitImage 应激活显示。");
                Assert.IsTrue(portraitImg.preserveAspect, "portraitImage 必须开启 preserveAspect = true 防止拉伸。");
                Assert.IsFalse(roleLabel.gameObject.activeSelf, "有头像时 roleLabelText 应保持隐藏。");
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 4. UnitSlotView 绑定无立绘单位时保持 roleLabelText 显示、portraitImage 隐藏
        // ==================================================================

        [Test]
        public void UnitSlotView_BindUnitWithoutPortrait_ShowsRoleLabelAndHidesPortrait()
        {
            GameObject root = null;
            try
            {
                UnitSlotView slot = CreateUnitSlotViewWithWidgets(out root, out Image portraitImg, out Component roleLabel);

                CharacterBase playerNoArt = CreateUnit("T283_NO_PORTRAIT_PLAYER", TeamSide.Player, RoleType.Tank);
                slot.BindUnit(playerNoArt);

                Assert.IsNull(portraitImg.sprite);
                Assert.IsFalse(portraitImg.gameObject.activeSelf, "无立绘单位应隐藏 portraitImage。");
                Assert.IsTrue(roleLabel.gameObject.activeSelf, "无立绘单位应显示 roleLabelText。");
                Assert.IsFalse(string.IsNullOrEmpty(GetTextProperty(roleLabel)));

                // 敌方槽位一视同仁：无立绘同样回退显示 roleLabelText、隐藏 portraitImage
                slot.ConfigureSlot(TeamSide.Enemy, 1);
                CharacterBase enemyNoArt = CreateUnit("T283_NO_PORTRAIT_ENEMY", TeamSide.Enemy, RoleType.Balanced);
                slot.BindUnit(enemyNoArt);

                Assert.IsNull(portraitImg.sprite);
                Assert.IsFalse(portraitImg.gameObject.activeSelf, "无立绘敌方单位应隐藏 portraitImage。");
                Assert.IsTrue(roleLabel.gameObject.activeSelf, "无立绘敌方单位应显示 roleLabelText。");
            }
            finally
            {
                DestroySafe(root);
            }
        }

        // ==================================================================
        // 5. UnitSlotView 未绑定 portraitImage 时自动创建 PortraitImage_Runtime 兜底显示头像
        // ==================================================================

        [Test]
        public void UnitSlotView_BindSpacetimeWithNullPortraitImage_CreatesRuntimeFallbackPortrait()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("T283_UnboundPortraitSlotRoot", typeof(RectTransform));
                UnitSlotView slot = root.AddComponent<UnitSlotView>();

                var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
                bgGo.transform.SetParent(root.transform, false);
                Image bgImg = bgGo.GetComponent<Image>();

                var contentGo = new GameObject("UnitContentRoot", typeof(RectTransform));
                contentGo.transform.SetParent(root.transform, false);

                Type tmpUguiType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
                Assert.IsNotNull(tmpUguiType, "未能加载 TMPro.TextMeshProUGUI 类型。");

                var labelGo = new GameObject("RoleLabel", typeof(RectTransform));
                labelGo.transform.SetParent(contentGo.transform, false);
                Component roleLabel = labelGo.AddComponent(tmpUguiType);

                var hpBarGo = new GameObject("HpBar", typeof(RectTransform), typeof(Image));
                hpBarGo.transform.SetParent(contentGo.transform, false);
                Image hpFill = hpBarGo.GetComponent<Image>();

                SetPrivateField(slot, "backgroundImage", bgImg);
                SetPrivateField(slot, "unitContentRoot", contentGo);
                SetPrivateField(slot, "roleLabelText", roleLabel);
                SetPrivateField(slot, "hpFillImage", hpFill);
                // 刻意不绑定 portraitImage（保持 null，模拟 MainBattle.unity 现状）
                Assert.IsNull(slot.ResolvedPortraitImage);

                CharacterBase spacetimeUnit = CreateUnit(SpacetimeUnitId, TeamSide.Player, RoleType.DPS);
                slot.BindUnit(spacetimeUnit);

                Image runtimePortrait = slot.ResolvedPortraitImage;
                Assert.IsNotNull(runtimePortrait, "portraitImage 为 null 且有立绘时应自动创建兜底 Image。");
                Assert.AreEqual("PortraitImage_Runtime", runtimePortrait.gameObject.name);
                Assert.AreSame(contentGo.transform, runtimePortrait.transform.parent);
                Assert.Less(
                    runtimePortrait.transform.GetSiblingIndex(),
                    hpBarGo.transform.GetSiblingIndex(),
                    "PortraitImage_Runtime 应位于血条之下，避免遮挡血条与文字。");
                Assert.AreSame(_spacetimeAvatarSprite, runtimePortrait.sprite);
                Assert.IsTrue(runtimePortrait.gameObject.activeSelf, "兜底头像 Image 应激活显示。");
                Assert.IsTrue(runtimePortrait.preserveAspect, "PortraitImage_Runtime 必须开启 preserveAspect = true。");
                Assert.IsFalse(runtimePortrait.raycastTarget, "PortraitImage_Runtime 不得拦截指针射线。");
                Assert.IsFalse(roleLabel.gameObject.activeSelf, "显示兜底头像时 roleLabelText 应隐藏。");

                // 幂等性校验：重复刷新或重新绑定不得重复创建多个 PortraitImage_Runtime
                slot.SyncFromBoundUnit();
                slot.BindUnit(spacetimeUnit);
                int runtimePortraitCount = 0;
                for (int i = 0; i < contentGo.transform.childCount; i++)
                {
                    if (contentGo.transform.GetChild(i).name == "PortraitImage_Runtime")
                    {
                        runtimePortraitCount++;
                    }
                }

                Assert.AreEqual(1, runtimePortraitCount, "EnsurePortraitImageFallbackIfNeeded 必须保持幂等，仅创建一个子对象。");
            }
            finally
            {
                DestroySafe(root);
            }
        }

        private Sprite CreateRuntimeSprite(string spriteName)
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = spriteName + "_Tex"
            };
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f));
            sprite.name = spriteName;
            _createdObjects.Add(sprite);
            _createdObjects.Add(tex);
            return sprite;
        }

        private static UnitSlotView CreateUnitSlotViewWithWidgets(
            out GameObject root,
            out Image portraitImage,
            out Component roleLabelText)
        {
            root = new GameObject("T283_UnitSlotRoot", typeof(RectTransform));
            UnitSlotView slot = root.AddComponent<UnitSlotView>();

            var portraitGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
            portraitGo.transform.SetParent(root.transform, false);
            portraitImage = portraitGo.GetComponent<Image>();

            Type tmpUguiType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpUguiType, "未能加载 TMPro.TextMeshProUGUI 类型。");

            var labelGo = new GameObject("RoleLabel", typeof(RectTransform));
            labelGo.transform.SetParent(root.transform, false);
            roleLabelText = labelGo.AddComponent(tmpUguiType);

            SetPrivateField(slot, "portraitImage", portraitImage);
            SetPrivateField(slot, "roleLabelText", roleLabelText);
            return slot;
        }

        private static string GetTextProperty(Component textComponent)
        {
            PropertyInfo prop = textComponent.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(prop, "未找到 text 属性。");
            return prop.GetValue(textComponent) as string;
        }

        private static CharacterBase CreateUnit(string unitId, TeamSide teamSide, RoleType roleType)
        {
            return new CharacterBase(
                roleType,
                teamSide,
                1,
                new SeededRandomSource(2830),
                unitId,
                maxHpOverride: 120,
                attackOverride: 30,
                defenseOverride: 8,
                speedOverride: 14);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"未找到私有字段 '{fieldName}'。");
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
