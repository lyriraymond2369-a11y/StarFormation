using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T23.2 角色专有词条 + 双层解释窗 + 审计器联动 EditMode 验收测试：
    /// 1) CharacterCustomKeyword 不可变、Trim、Token 与非法/重名/与全局词条重名校验；
    /// 2) CharacterDefinition -> CharacterProfile（含 WithStats / WithRarity / WithElement）完整透传，旧构造默认为空；
    /// 3) CharacterKeywordAuditor：角色自带专有词条归类为 RegisteredCustom（HasErrors == false）；
    ///    专有词条描述内部误写 【回血-20】 能被检出错误；未登记陌生令牌仍为 UnknownToken；
    /// 4) UI 双层提取：仅引用的专有词条按出现顺序去重进入右侧自动解释卡；
    ///    普通词条不进入右侧专有词条卡（仍走二级小浮窗）；无专有词条时右侧卡隐藏。
    /// </summary>
    public sealed class T232CharacterCustomKeywordsTests
    {
        private const string BasicAttackDescription = "对目标造成一次测试伤害";
        private const string UltimateDescription = "对目标造成一次测试大招伤害";

        // ==================================================================
        // Part 1: CharacterCustomKeyword 数据契约
        // ==================================================================

        [Test]
        public void CustomKeyword_Constructor_TrimsAndExposesReadOnlyImmutableContract()
        {
            var keyword = new CharacterCustomKeyword("  星辉余烬  ", "  回合结束时附加灼烧。  ");

            Assert.AreEqual("星辉余烬", keyword.Name);
            Assert.AreEqual("回合结束时附加灼烧。", keyword.Description);
            Assert.AreEqual("【星辉余烬】", keyword.Token);

            Type type = typeof(CharacterCustomKeyword);
            Assert.IsTrue(type.IsSealed, "CharacterCustomKeyword must be sealed.");
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsFalse(property.CanWrite, "Property must be read-only: " + property.Name);
            }

            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (field.IsStatic)
                {
                    continue;
                }

                Assert.IsTrue(field.IsPrivate, "Instance field must be private: " + field.Name);
                Assert.IsTrue(field.IsInitOnly, "Instance field must be readonly: " + field.Name);
            }
        }

        [Test]
        public void CustomKeyword_Constructor_RejectsInvalidArguments()
        {
            Assert.Throws<ArgumentNullException>(() => new CharacterCustomKeyword(null, "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword(string.Empty, "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("   ", "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉\u25B6余烬", "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("【星辉】", "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉[余烬]", "有效描述"));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉(余烬)", "有效描述"));

            Assert.Throws<ArgumentNullException>(() => new CharacterCustomKeyword("星辉余烬", null));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉余烬", string.Empty));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉余烬", "   "));
            Assert.Throws<ArgumentException>(() => new CharacterCustomKeyword("星辉余烬", "描述包含\u25B6禁用符号"));
        }

        [Test]
        public void NormalizeAndValidateList_ReturnsImmutableSnapshot_AndRejectsInvalidEntries()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】。");
            var source = new List<CharacterCustomKeyword> { first, second };

            IReadOnlyList<CharacterCustomKeyword> normalized =
                CharacterCustomKeyword.NormalizeAndValidateList(source);

            source.Clear();
            Assert.AreEqual(2, normalized.Count, "归一化结果必须是独立快照，不受原列表后续修改影响。");
            Assert.AreSame(first, normalized[0]);
            Assert.AreSame(second, normalized[1]);
            Assert.IsFalse(normalized is List<CharacterCustomKeyword>);
            Assert.Throws<NotSupportedException>(() =>
            {
                var writable = (IList<CharacterCustomKeyword>)normalized;
                writable.Add(first);
            });

            IReadOnlyList<CharacterCustomKeyword> nullList =
                CharacterCustomKeyword.NormalizeAndValidateList(null);
            IReadOnlyList<CharacterCustomKeyword> emptyList =
                CharacterCustomKeyword.NormalizeAndValidateList(new CharacterCustomKeyword[0]);
            Assert.IsNotNull(nullList);
            Assert.AreEqual(0, nullList.Count);
            Assert.AreEqual(0, emptyList.Count);

            Assert.Throws<ArgumentException>(() =>
                CharacterCustomKeyword.NormalizeAndValidateList(new CharacterCustomKeyword[] { first, null }));

            Assert.Throws<ArgumentException>(() =>
                CharacterCustomKeyword.NormalizeAndValidateList(new[]
                {
                    new CharacterCustomKeyword("星辉余烬", "第一条描述。"),
                    new CharacterCustomKeyword("星辉余烬", "重名的第二条描述。")
                }));

            // 与全局 KeywordCatalog（53 项）重名：默认拒绝以免双层解释冲突
            Assert.Throws<ArgumentException>(() =>
                CharacterCustomKeyword.NormalizeAndValidateList(new[]
                {
                    new CharacterCustomKeyword("护盾", "与全局词条重名的专有词条。")
                }));
        }

        [Test]
        public void ExtractReferencedFromTexts_OrdersAndDeduplicates_ExcludesGlobalAndUnknownTokens()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】。");
            var third = new CharacterCustomKeyword("潮汐回响", "每次受击后获得【护盾-120】。");
            var keywords = new[] { first, second, third };

            IReadOnlyList<CharacterCustomKeyword> extracted = CharacterCustomKeyword.ExtractReferencedFromTexts(
                keywords,
                "先触发【龙盾鎏辉】，普攻引用【护盾-200】与【未登记陌生词】，再触发【星辉余烬】。",
                "随后再次引用【龙盾鎏辉】与【潮汐回响】，结尾【星辉余烬】。");

            CollectionAssert.AreEqual(
                new[] { "龙盾鎏辉", "星辉余烬", "潮汐回响" },
                extracted.Select(k => k.Name).ToArray());
            Assert.AreSame(second, extracted[0]);
            Assert.AreSame(first, extracted[1]);
            Assert.AreSame(third, extracted[2]);

            IReadOnlyList<CharacterCustomKeyword> singleText =
                CharacterCustomKeyword.ExtractReferencedFromText(first.Description, keywords);
            Assert.AreEqual(0, singleText.Count, "专有词条描述内嵌的全局词条不应被当作专有词条提取。");

            IReadOnlyList<CharacterCustomKeyword> noMatch =
                CharacterCustomKeyword.ExtractReferencedFromText("只有【护盾-200】与【连携】。", keywords);
            Assert.AreEqual(0, noMatch.Count);

            Assert.AreEqual(0, CharacterCustomKeyword.ExtractReferencedFromText("【星辉余烬】", null).Count);
            Assert.AreEqual(0, CharacterCustomKeyword.ExtractReferencedFromText(null, keywords).Count);
        }

        // ==================================================================
        // Part 2: CharacterDefinition -> CharacterProfile 全链路透传
        // ==================================================================

        [Test]
        public void LegacyConstructors_DefaultCustomKeywordsToEmptyReadOnlyCollection()
        {
            // 旧签名（不传 customKeywords）必须保持源码/二进制兼容且默认为空
            CharacterDefinition legacyDefinition = CreateLegacyDefinition();
            Assert.IsNotNull(legacyDefinition.CustomKeywords);
            Assert.AreEqual(0, legacyDefinition.CustomKeywords.Count);
            Assert.IsFalse(legacyDefinition.CustomKeywords is List<CharacterCustomKeyword>);
            Assert.Throws<NotSupportedException>(() =>
            {
                var writable = (IList<CharacterCustomKeyword>)legacyDefinition.CustomKeywords;
                writable.Add(new CharacterCustomKeyword("星辉余烬", "描述"));
            });

            CharacterProfile legacyProfile = CreateLegacyProfile();
            Assert.IsNotNull(legacyProfile.CustomKeywords);
            Assert.AreEqual(0, legacyProfile.CustomKeywords.Count);
            Assert.IsFalse(legacyProfile.TryGetCustomKeyword("星辉余烬", out _));

            CharacterProfile projected = legacyDefinition.ToCharacterProfile();
            Assert.IsNotNull(projected.CustomKeywords);
            Assert.AreEqual(0, projected.CustomKeywords.Count);
        }

        [Test]
        public void DefinitionToProfile_WithMethods_PreserveCustomKeywordsInOrder()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】。");
            var keywords = new[] { first, second };

            CharacterDefinition definition = CreateDefinition(
                customKeywords: keywords,
                basicAttackDescription: "造成伤害并施加【星辉余烬】。");
            AssertCustomKeywords(definition.CustomKeywords, "Definition.CustomKeywords", "星辉余烬", "龙盾鎏辉");

            CharacterDefinition withStats = definition.WithStats(210, 35, 14, 18);
            Assert.AreEqual(210, withStats.MaxHp);
            AssertCustomKeywords(withStats.CustomKeywords, "WithStats", "星辉余烬", "龙盾鎏辉");

            CharacterDefinition withRarity = withStats.WithRarity(RarityTier.ThreeStar);
            Assert.AreEqual(RarityTier.ThreeStar, withRarity.Rarity);
            AssertCustomKeywords(withRarity.CustomKeywords, "WithRarity", "星辉余烬", "龙盾鎏辉");

            CharacterDefinition withElement = withRarity.WithElement(ElementType.Hydro);
            Assert.AreEqual(ElementType.Hydro, withElement.Element);
            AssertCustomKeywords(withElement.CustomKeywords, "WithElement", "星辉余烬", "龙盾鎏辉");

            CharacterProfile profile = withElement.ToCharacterProfile();
            Assert.AreEqual(ElementType.Hydro, profile.Element);
            Assert.AreEqual(RarityTier.ThreeStar, profile.Rarity);
            AssertCustomKeywords(profile.CustomKeywords, "ToCharacterProfile", "星辉余烬", "龙盾鎏辉");
            Assert.IsTrue(profile.TryGetCustomKeyword(" 龙盾鎏辉 ", out CharacterCustomKeyword found));
            Assert.AreSame(second, found);
            Assert.IsFalse(profile.TryGetCustomKeyword("未登记词条", out CharacterCustomKeyword missing));
            Assert.IsNull(missing);
            Assert.IsFalse(profile.TryGetCustomKeyword(null, out _));

            // 直接构造 CharacterProfile 亦支持专有词条并保持不可变校验
            CharacterProfile directProfile = new CharacterProfile(
                displayName: "星辉·凛",
                title: "流火枪骑",
                basicAttackName: "星陨",
                basicAttackDescription: "对目标造成伤害并施加【星辉余烬】。",
                ultimateName: "余烬天坠",
                ultimateDescription: "引燃全场【星辉余烬】。",
                customKeywords: keywords);
            AssertCustomKeywords(directProfile.CustomKeywords, "CharacterProfile ctor", "星辉余烬", "龙盾鎏辉");
        }

        [Test]
        public void FactoriesAndConstructors_ValidateAndPassCustomKeywords()
        {
            var keyword = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var keywords = new[] { keyword };

            CharacterDefinition tank = CharacterDefinition.CreateTank(
                "T232_TANK", "铁壁·岳", "磐石", RarityTier.TwoStar, 200, 18, 16, 8,
                "盾击", BasicAttackDescription, "壁垒", UltimateDescription, string.Empty, string.Empty,
                customKeywords: keywords);
            CharacterDefinition dps = CharacterDefinition.CreateDps(
                "T232_DPS", "星辉·凛", "流火", RarityTier.TwoStar, 120, 28, 8, 12,
                "星陨", BasicAttackDescription, "余烬天坠", UltimateDescription, string.Empty, string.Empty,
                customKeywords: keywords);
            CharacterDefinition balanced = CharacterDefinition.CreateBalanced(
                "T232_BAL", "游云·澈", "均衡", RarityTier.TwoStar, 140, 23, 11, 11,
                "流云击", BasicAttackDescription, "天衡", UltimateDescription, string.Empty, string.Empty,
                customKeywords: keywords);
            CharacterDefinition speedster = CharacterDefinition.CreateSpeedster(
                "T232_SPD", "疾风·岚", "逐风", RarityTier.TwoStar, 105, 25, 7, 16,
                "风刃", BasicAttackDescription, "千风", UltimateDescription, string.Empty, string.Empty,
                customKeywords: keywords);

            foreach (CharacterDefinition definition in new[] { tank, dps, balanced, speedster })
            {
                AssertCustomKeywords(definition.CustomKeywords, definition.UnitId, "星辉余烬");
                AssertCustomKeywords(definition.ToCharacterProfile().CustomKeywords, definition.UnitId + " profile", "星辉余烬");
            }

            var duplicated = new[]
            {
                new CharacterCustomKeyword("星辉余烬", "第一份描述。"),
                new CharacterCustomKeyword("星辉余烬", "第二份描述。")
            };
            Assert.Throws<ArgumentException>(() => CreateDefinition(customKeywords: duplicated));

            var conflicting = new[] { new CharacterCustomKeyword("护盾", "与全局词条重名。") };
            Assert.Throws<ArgumentException>(() => CreateDefinition(customKeywords: conflicting));
            Assert.Throws<ArgumentException>(() => new CharacterProfile(
                displayName: "测试角色",
                title: "测试称号",
                basicAttackName: "普攻",
                basicAttackDescription: BasicAttackDescription,
                ultimateName: "大招",
                ultimateDescription: UltimateDescription,
                customKeywords: conflicting));
        }

        // ==================================================================
        // Part 3: CharacterKeywordAuditor 联动
        // ==================================================================

        [Test]
        public void AuditDefinitionAndProfile_CustomKeyword_ClassifiedRegisteredCustomWithoutErrors()
        {
            Assert.AreEqual((int)KeywordAuditStatus.RegisteredImplemented, 0);
            Assert.AreEqual((int)KeywordAuditStatus.RegisteredTextOnly, 1);
            Assert.AreEqual((int)KeywordAuditStatus.UnknownToken, 2);
            Assert.AreEqual((int)KeywordAuditStatus.RegisteredCustom, 3);

            var custom = new CharacterCustomKeyword("星辉余烬", "回合结束时对目标施加【护盾-200】并附加灼烧。");
            CharacterDefinition definition = CreateDefinition(
                customKeywords: new[] { custom },
                basicAttackDescription: "造成伤害并施加【星辉余烬】。",
                ultimateDescription: "引燃全场【星辉余烬】。",
                passiveTriggerLayer: "每 1 个【己方小回合】结束时触发【星辉余烬】。");

            CharacterKeywordAuditReport definitionReport = CharacterKeywordAuditor.Default.AuditDefinition(definition);

            Assert.IsFalse(definitionReport.HasErrors,
                "已登记专有词条不应报错：" + definitionReport.FormatSummary());
            Assert.AreEqual(0, definitionReport.UnknownCount);
            Assert.AreEqual(3, definitionReport.CustomCount);
            Assert.AreEqual(1, definitionReport.ImplementedCount, "专有词条描述内的【护盾-200】应按全局已实装词条统计。");
            Assert.GreaterOrEqual(definitionReport.TextOnlyCount, 1, "【己方小回合】仍归类为 RegisteredTextOnly。");
            Assert.AreEqual(KeywordAuditStatus.RegisteredTextOnly,
                definitionReport.Findings.Single(f => f.RawToken == "【己方小回合】").Status);

            KeywordAuditFinding[] customFindings = definitionReport.Findings
                .Where(f => f.Status == KeywordAuditStatus.RegisteredCustom)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { "普攻", "大招", "被动-触发层" },
                customFindings.Select(f => f.FieldName).ToArray());
            Assert.IsTrue(customFindings.All(f => f.RawToken == "【星辉余烬】"));
            Assert.IsTrue(customFindings.All(f => f.KeywordId == "星辉余烬"));
            Assert.IsTrue(customFindings.All(f => f.Message.Length > 0));

            string summary = definitionReport.FormatSummary();
            StringAssert.Contains("[通过]", summary);
            StringAssert.Contains("专有:3", summary);
            StringAssert.Contains("[专有] 普攻 > 【星辉余烬】", summary);
            StringAssert.DoesNotContain("\u25B6", summary);

            CharacterProfile profile = definition.ToCharacterProfile();
            CharacterKeywordAuditReport profileReport = CharacterKeywordAuditor.Default.AuditProfile(definition.UnitId, profile);
            Assert.IsFalse(profileReport.HasErrors, "AuditProfile 同样不应误报专有词条：" + profileReport.FormatSummary());
            Assert.AreEqual(0, profileReport.UnknownCount);
            Assert.AreEqual(3, profileReport.CustomCount);
            Assert.AreEqual(3, profileReport.Findings.Count(f => f.Status == KeywordAuditStatus.RegisteredCustom));
        }

        [Test]
        public void AuditCustomKeywordDescription_InnerInvalidToken_DetectedAsUnknownError()
        {
            var broken = new CharacterCustomKeyword("星辉余烬", "回合结束时触发【回血-20】并附加灼烧。");
            CharacterDefinition definition = CreateDefinition(
                customKeywords: new[] { broken },
                basicAttackDescription: "造成伤害并施加【星辉余烬】。");

            CharacterKeywordAuditReport definitionReport = CharacterKeywordAuditor.Default.AuditDefinition(definition);

            Assert.IsTrue(definitionReport.HasErrors);
            Assert.AreEqual(1, definitionReport.UnknownCount);
            Assert.AreEqual(1, definitionReport.CustomCount);
            KeywordAuditFinding unknown = definitionReport.Findings.Single(f => f.Status == KeywordAuditStatus.UnknownToken);
            Assert.AreEqual("专有词条-星辉余烬", unknown.FieldName);
            Assert.AreEqual("【回血-20】", unknown.RawToken);
            StringAssert.Contains("[存在错误]", definitionReport.FormatSummary());
            StringAssert.Contains("专有词条-星辉余烬 > 【回血-20】", definitionReport.FormatSummary());

            CharacterKeywordAuditReport profileReport = CharacterKeywordAuditor.Default.AuditProfile(
                definition.UnitId,
                definition.ToCharacterProfile());
            Assert.IsTrue(profileReport.HasErrors, "AuditProfile 必须递归审计专有词条自身描述。");
            KeywordAuditFinding profileUnknown = profileReport.Findings.Single(f => f.Status == KeywordAuditStatus.UnknownToken);
            Assert.AreEqual("专有词条-星辉余烬", profileUnknown.FieldName);
            Assert.AreEqual("【回血-20】", profileUnknown.RawToken);
            Assert.AreEqual(1, profileReport.CustomCount);
        }

        [Test]
        public void AuditUnregisteredToken_StillUnknownToken_WithOrWithoutCustomList()
        {
            var custom = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            CharacterDefinition definition = CreateDefinition(
                customKeywords: new[] { custom },
                basicAttackDescription: "造成伤害并施加【星辉余烬】与【玄冰印记】。");

            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditDefinition(definition);
            Assert.IsTrue(report.HasErrors, "未登记的陌生令牌必须仍归为 UnknownToken。");
            Assert.AreEqual(1, report.CustomCount);
            Assert.AreEqual(1, report.UnknownCount);
            KeywordAuditFinding unknown = report.Findings.Single(f => f.Status == KeywordAuditStatus.UnknownToken);
            Assert.AreEqual("【玄冰印记】", unknown.RawToken);
            Assert.AreEqual("普攻", unknown.FieldName);

            // AuditText 传入自定义列表：已登记为 RegisteredCustom，未登记仍为 UnknownToken
            CharacterKeywordAuditReport textReport = CharacterKeywordAuditor.Default.AuditText(
                "施加【星辉余烬】，并尝试【玄冰印记】。",
                "测试",
                new[] { custom });
            Assert.AreEqual(1, textReport.CustomCount);
            Assert.AreEqual(1, textReport.UnknownCount);
            Assert.IsTrue(textReport.HasErrors);
            Assert.AreEqual(KeywordAuditStatus.RegisteredCustom,
                textReport.Findings.Single(f => f.RawToken == "【星辉余烬】").Status);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken,
                textReport.Findings.Single(f => f.RawToken == "【玄冰印记】").Status);

            // 不传自定义列表时，曾登记过的专有令牌在纯文本审计中仍为 UnknownToken
            CharacterKeywordAuditReport bareReport = CharacterKeywordAuditor.Default.AuditText("施加【星辉余烬】。", "测试");
            Assert.AreEqual(1, bareReport.UnknownCount);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, bareReport.Findings[0].Status);
        }

        // ==================================================================
        // Part 4: UI 双层提取与右侧自动专有词条卡
        // ==================================================================

        [Test]
        public void CharacterInfoPageView_ExtractSlotCustomKeywords_OrdersDeduplicatesAndFiltersNormalKeywords()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】。");
            var third = new CharacterCustomKeyword("潮汐回响", "每次受击后获得【护盾-120】。");

            CharacterProfile profile = new CharacterProfile(
                displayName: "星辉·凛",
                title: "流火枪骑",
                basicAttackName: "星陨",
                basicAttackDescription: "对目标造成伤害并施加【龙盾鎏辉】与【护盾-200】，随后触发【星辉余烬】，再次强调【龙盾鎏辉】。",
                ultimateName: "余烬天坠",
                ultimateDescription: "引爆全场【潮汐回响】并施加【星辉余烬】。",
                passiveName: "余烬", 
                passiveDescription: "每回合首次受击触发【星辉余烬】。",
                customKeywords: new[] { first, second, third });

            IReadOnlyList<CharacterCustomKeyword> basic =
                CharacterInfoPageView.ExtractSlotCustomKeywords(profile, CharacterInfoPageView.SkillSlotKind.BasicAttack);
            CollectionAssert.AreEqual(
                new[] { "龙盾鎏辉", "星辉余烬" },
                basic.Select(k => k.Name).ToArray(),
                "普攻只提取且按出现顺序去重引用的专有词条，普通词条【护盾-200】不得混入。");

            IReadOnlyList<CharacterCustomKeyword> passive =
                CharacterInfoPageView.ExtractSlotCustomKeywords(profile, CharacterInfoPageView.SkillSlotKind.Passive);
            CollectionAssert.AreEqual(new[] { "星辉余烬" }, passive.Select(k => k.Name).ToArray());

            IReadOnlyList<CharacterCustomKeyword> ultimate =
                CharacterInfoPageView.ExtractSlotCustomKeywords(profile, CharacterInfoPageView.SkillSlotKind.Ultimate);
            CollectionAssert.AreEqual(
                new[] { "潮汐回响", "星辉余烬" },
                ultimate.Select(k => k.Name).ToArray());

            CharacterProfile noCustomProfile = new CharacterProfile(
                displayName: "无名",
                title: "无专有",
                basicAttackName: "普攻",
                basicAttackDescription: "对目标施加【星辉余烬】并获得【护盾-200】。",
                ultimateName: "大招",
                ultimateDescription: UltimateDescription);
            Assert.AreEqual(0, CharacterInfoPageView.ExtractSlotCustomKeywords(
                noCustomProfile, CharacterInfoPageView.SkillSlotKind.BasicAttack).Count);
            Assert.AreEqual(0, CharacterInfoPageView.ExtractSlotCustomKeywords(
                null, CharacterInfoPageView.SkillSlotKind.BasicAttack).Count);
        }

        [Test]
        public void KeywordTooltipCard_BindCustomKeyword_ShowsCustomTagAndKeepsNestedGlobalLink()
        {
            var nested = new CharacterCustomKeyword(
                "龙盾鎏辉",
                "回合开始时获得【护盾-300】，并再次强调【龙盾鎏辉】。" + "\n" + "持续 2 回合。");
            KeywordTooltipCardView card = CreateRuntimeFallbackCardViaReflection();
            try
            {
                card.BindCustomKeyword(nested, new KeywordTextParser());

                Assert.IsTrue(card.IsCustomKeywordBound);
                Assert.AreSame(nested, card.BoundCustomKeyword);
                Assert.IsNull(card.BoundKeyword);
                Assert.IsTrue(card.IsVisible);
                Assert.AreEqual("[专有词条]", ReadTmpFieldText(card, "categoryBadgeText"));
                StringAssert.Contains("【龙盾鎏辉】", ReadTmpFieldText(card, "keywordNameText"));
                StringAssert.Contains("#22D3EE", ReadTmpFieldText(card, "keywordNameText"));

                string description = card.DisplayedDescription;
                StringAssert.Contains("<link=\"kw_shield", description,
                    "专有词条正文内嵌的全局普通词条必须保留 <link> 以触发二级小浮窗。");
                StringAssert.Contains("【龙盾鎏辉】", description);
                StringAssert.DoesNotContain("\u25B6", description);

                // 切回普通词条后，专有绑定状态必须清空
                KeywordTextParser parser = new KeywordTextParser();
                Assert.IsTrue(parser.TryParseSingleToken("【护盾-200】", out KeywordTextToken normalToken));
                card.BindToken(normalToken, parser);
                Assert.IsFalse(card.IsCustomKeywordBound);
                Assert.IsNull(card.BoundCustomKeyword);
                Assert.IsNotNull(card.BoundKeyword);
                Assert.AreEqual("护盾", card.BoundKeyword.DisplayName);

                card.BindCustomKeyword(null, parser);
                Assert.IsFalse(card.IsVisible);
                Assert.IsFalse(card.IsCustomKeywordBound);
            }
            finally
            {
                DestroySafe(card != null ? card.gameObject : null);
            }
        }

        [Test]
        public void KeywordTooltipCard_FormatRichText_HighlightsCustomCyanAndKeepsNormalLink()
        {
            var custom = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            KeywordParseResult parsed = new KeywordTextParser().Parse("触发【星辉余烬】并获得【护盾-200】。");

            string formatted = KeywordTooltipCardView.FormatRichText(parsed, new[] { custom });

            StringAssert.Contains("<color=#22D3EE><b>【星辉余烬】</b></color>", formatted);
            StringAssert.Contains("<link=\"kw_shield", formatted);
            StringAssert.Contains("【星御-200】", formatted);
            StringAssert.DoesNotContain("<link=\"kw_custom", formatted);
            StringAssert.DoesNotContain("\u25B6", formatted);

            string plainFormatted = KeywordTooltipCardView.FormatRichText(parsed);
            StringAssert.DoesNotContain("#22D3EE", plainFormatted, "旧签名未传专有词条时不得对专有令牌着色。");
        }

        [Test]
        public void UnitHoverTooltip_ShowSkillSlot_ReferencedCustomKeywordsFillRightSideCardsInOrder()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】，并再次强调【龙盾鎏辉】。");

            GameObject host = new GameObject("T232_TooltipHost", typeof(RectTransform));
            UnitHoverTooltipView tooltip = host.AddComponent<UnitHoverTooltipView>();
            Component descComponent = AddTmpTextComponent("T232_SkillDescription", out GameObject descGo);
            try
            {
                SetPrivateField(tooltip, "skillDescriptionText", descComponent);

                tooltip.ShowSkillSlot(
                    "> 普攻：星陨",
                    "造成伤害并施加【星辉余烬】，同时获得【护盾-200】，随后触发【龙盾鎏辉】并再次强调【星辉余烬】。",
                    Vector2.zero,
                    new KeywordTextParser(),
                    new[] { first, second });

                CollectionAssert.AreEqual(
                    new[] { "星辉余烬", "龙盾鎏辉" },
                    tooltip.ActiveCustomSideKeywords.Select(k => k.Name).ToArray(),
                    "右侧专有词条卡必须按出现顺序去重展示当前文案引用的专有词条。");
                CollectionAssert.IsEmpty(tooltip.ActiveSideKeywords,
                    "全局普通词条【护盾-200】不得进入右侧专有词条卡/普通侧边区。");

                Assert.IsTrue(tooltip.IsSideCardContainerVisible, "存在专有词条时右侧卡容器应自动显示。");
                RectTransform container = tooltip.ActiveSideContainerRect;
                Assert.IsNotNull(container);
                Assert.AreEqual("CustomKeywordSideContainer_Runtime", container.name);

                KeywordTooltipCardView[] visibleCards = container
                    .GetComponentsInChildren<KeywordTooltipCardView>(false)
                    .Where(c => c != null && c.IsVisible)
                    .ToArray();
                Assert.AreEqual(2, visibleCards.Length, "应生成 2 张右侧专有词条解释卡（按序去重后）。");
                CollectionAssert.AreEqual(
                    new[] { "星辉余烬", "龙盾鎏辉" },
                    visibleCards.Select(c => c.BoundCustomKeyword.Name).ToArray());
                Assert.IsTrue(visibleCards.All(c => c.IsCustomKeywordBound && c.BoundKeyword == null),
                    "右侧卡必须全部为专有词条绑定，不得混入普通词条卡。");
                StringAssert.Contains("回合结束时附加灼烧", visibleCards[0].DisplayedDescription);
                StringAssert.Contains("<link=\"kw_shield", visibleCards[1].DisplayedDescription,
                    "专有词条描述内的普通词条保留可交互链接。");

                string highlighted = ReadTmpTextProperty(descComponent);
                StringAssert.Contains("<color=#22D3EE><b>【星辉余烬】</b></color>", highlighted);
                StringAssert.Contains("<link=\"kw_shield", highlighted);
                StringAssert.DoesNotContain("\u25B6", highlighted);
            }
            finally
            {
                DestroySafe(descGo);
                DestroySafe(host);
            }
        }

        [Test]
        public void UnitHoverTooltip_ShowSkillSlot_NormalOnlyOrUnreferencedCustom_HidesRightSideCards()
        {
            var unreferenced = new CharacterCustomKeyword("潮汐回响", "每次受击后获得【护盾-120】。");

            GameObject host = new GameObject("T232_TooltipNormalHost", typeof(RectTransform));
            UnitHoverTooltipView tooltip = host.AddComponent<UnitHoverTooltipView>();
            try
            {
                // 仅引用普通词条 + 角色登记了但当前文案未引用的专有词条：右侧专有词条卡不得显示
                tooltip.ShowSkillSlot(
                    "> 普攻：盾击",
                    "获得【护盾-200】并触发【连携】。",
                    Vector2.zero,
                    new KeywordTextParser(),
                    new[] { unreferenced });

                CollectionAssert.IsEmpty(tooltip.ActiveCustomSideKeywords);
                CollectionAssert.IsEmpty(tooltip.ActiveSideKeywords,
                    "普通词条不得混入右侧专有词条卡。");
                Assert.IsFalse(tooltip.IsSideCardContainerVisible, "无引用专有词条时右侧卡容器应隐藏。");
                Assert.IsNull(tooltip.ActiveSideContainerRect);

                // 普通词条仍走二级小浮窗
                Assert.IsTrue(tooltip.ShowHoveredKeywordToken("【护盾-200】", new Vector2(40f, 40f), new KeywordTextParser()));
                Assert.IsTrue(tooltip.IsHoveredKeywordPopupVisible);
                Assert.AreEqual("【护盾-200】", tooltip.ActiveHoveredKeywordTokenText);
                StringAssert.Contains("星御", tooltip.ActiveHoveredKeywordDescription);
                Assert.IsFalse(tooltip.IsSideCardContainerVisible, "二级浮窗弹出不应唤醒右侧专有词条卡。");

                // 不传任何专有词条列表：右侧卡保持隐藏
                tooltip.HideHoveredKeywordToken();
                tooltip.ShowSkillSlot(
                    "> 普攻：盾击",
                    "获得【护盾-200】与【连携】。",
                    Vector2.zero);
                CollectionAssert.IsEmpty(tooltip.ActiveCustomSideKeywords);
                Assert.IsFalse(tooltip.IsSideCardContainerVisible);

                // 纯文本无任何令牌：右侧卡保持隐藏
                tooltip.ShowSkillSlot("> 普攻：盾击", "对目标造成一次普通伤害。", Vector2.zero);
                Assert.IsFalse(tooltip.IsSideCardContainerVisible);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        [Test]
        public void UnitHoverTooltip_ShowProfile_ExtractsCustomKeywordsAcrossSkillSlots()
        {
            var first = new CharacterCustomKeyword("星辉余烬", "回合结束时附加灼烧。");
            var second = new CharacterCustomKeyword("龙盾鎏辉", "回合开始时获得【护盾-300】。");
            CharacterProfile profile = new CharacterProfile(
                displayName: "星辉·凛",
                title: "流火枪骑",
                basicAttackName: "星陨",
                basicAttackDescription: "造成伤害并施加【星辉余烬】。",
                ultimateName: "余烬天坠",
                ultimateDescription: "引爆全场【龙盾鎏辉】。",
                passiveDescription: "首次受击触发【星辉余烬】。",
                customKeywords: new[] { first, second });

            GameObject host = new GameObject("T232_TooltipProfileHost", typeof(RectTransform));
            UnitHoverTooltipView tooltip = host.AddComponent<UnitHoverTooltipView>();
            try
            {
                tooltip.Show("星辉·凛", "HP 120/120", profile, null, Vector2.zero);

                CollectionAssert.AreEqual(
                    new[] { "星辉余烬", "龙盾鎏辉" },
                    tooltip.ActiveCustomSideKeywords.Select(k => k.Name).ToArray(),
                    "Show(profile) 应按被动/普攻/大招引用顺序去重展示专有词条。");
                Assert.IsTrue(tooltip.IsSideCardContainerVisible);
                RectTransform container = tooltip.ActiveSideContainerRect;
                Assert.IsNotNull(container);
                Assert.AreEqual(2, container.GetComponentsInChildren<KeywordTooltipCardView>(false)
                    .Count(c => c != null && c.IsVisible && c.IsCustomKeywordBound));
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private static void AssertCustomKeywords(
            IReadOnlyList<CharacterCustomKeyword> actual,
            string label,
            params string[] expectedNames)
        {
            Assert.IsNotNull(actual, label + " CustomKeywords must not be null.");
            Assert.AreEqual(expectedNames.Length, actual.Count, label + " CustomKeywords count mismatch.");
            CollectionAssert.AreEqual(expectedNames, actual.Select(k => k.Name).ToArray(), label + " CustomKeywords order mismatch.");
        }

        private static CharacterDefinition CreateLegacyDefinition()
        {
            return new CharacterDefinition(
                unitId: "T232_LEGACY_DEF",
                displayName: "旧签名角色",
                title: "旧构造",
                roleType: RoleType.DPS,
                rarity: RarityTier.OneStar,
                maxHp: 120,
                attack: 25,
                defense: 8,
                speed: 12,
                basicAttackName: "测试普攻",
                basicAttackDescription: BasicAttackDescription,
                ultimateName: "测试大招",
                ultimateDescription: UltimateDescription,
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty);
        }

        private static CharacterProfile CreateLegacyProfile()
        {
            return new CharacterProfile(
                displayName: "旧签名角色",
                title: "旧构造",
                basicAttackName: "测试普攻",
                basicAttackDescription: BasicAttackDescription,
                ultimateName: "测试大招",
                ultimateDescription: UltimateDescription);
        }

        private static CharacterDefinition CreateDefinition(
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null,
            string basicAttackDescription = BasicAttackDescription,
            string ultimateDescription = UltimateDescription,
            string passiveTriggerLayer = null,
            RoleType roleType = RoleType.DPS,
            RarityTier rarity = RarityTier.OneStar,
            ElementType element = ElementType.None)
        {
            return new CharacterDefinition(
                unitId: "T232_DEF_" + roleType,
                displayName: "T232测试角色",
                title: "测试定位",
                roleType: roleType,
                rarity: rarity,
                maxHp: 120,
                attack: 25,
                defense: 8,
                speed: 12,
                basicAttackName: "星陨",
                basicAttackDescription: basicAttackDescription,
                ultimateName: "余烬天坠",
                ultimateDescription: ultimateDescription,
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: passiveTriggerLayer,
                element: element,
                basicAttackMultiplier: 1.0,
                ultimateMultiplier: 1.5,
                customKeywords: customKeywords);
        }

        private static KeywordTooltipCardView CreateRuntimeFallbackCardViaReflection()
        {
            // 避免测试程序集直接引用 Unity.TextMeshPro（CreateRuntimeFallbackCard 第二个参数为 TMP_Text）
            MethodInfo create = typeof(KeywordTooltipCardView).GetMethod(
                "CreateRuntimeFallbackCard",
                BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(create, "CreateRuntimeFallbackCard must exist.");
            return (KeywordTooltipCardView)create.Invoke(null, new object[] { null, null, "T232_CustomCardHost" });
        }

        private static Component AddTmpTextComponent(string name, out GameObject host)
        {
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(tmpType, "TMPro.TextMeshProUGUI must be available in the editor.");
            host = new GameObject(name, typeof(RectTransform));
            return host.AddComponent(tmpType);
        }

        private static string ReadTmpTextProperty(Component tmpComponent)
        {
            PropertyInfo textProperty = tmpComponent.GetType().GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(textProperty, "TMP text property must exist.");
            return (string)textProperty.GetValue(tmpComponent, null);
        }

        private static string ReadTmpFieldText(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Missing field: " + fieldName);
            object value = field.GetValue(target);
            if (value == null)
            {
                return string.Empty;
            }

            PropertyInfo textProperty = value.GetType().GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            return textProperty != null ? (string)textProperty.GetValue(value, null) : string.Empty;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Missing field: " + fieldName);
            field.SetValue(target, value);
        }

        private static void DestroySafe(UnityEngine.Object target)
        {
            if (target != null)
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
