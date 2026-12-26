using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T22 角色战斗属性可选显式覆写 EditMode 验收测试：
    /// 1) 全部 null 时与原 RoleAttributeTemplates 职业默认 100% 一致；
    /// 2) 显式传入暴击/防暴/格挡/破击/大招上限 5 项时，
    ///    CharacterDefinition -> UnitTemplate -> CharacterBase 完整透传并精确生效；
    /// 3) 部分覆写时仅覆写项生效，其余项仍走职业默认；
    /// 4) 非法概率（<0 / >1 / NaN / Infinity）与大招上限 <=0 在定义/模板/角色三层均抛异常；
    /// 5) CharacterInfoPageView 与 UnitHoverTooltipView 读取并展示覆写后的最终属性；
    /// 6) 既有构造签名、工厂方法与不可变更新保持向后兼容。
    /// </summary>
    public sealed class T22CharacterStatOverridesTests
    {
        private const string BasicAttackName = "测试普攻";
        private const string BasicAttackDescription = "对目标造成一次测试伤害";
        private const string UltimateName = "测试大招";
        private const string UltimateDescription = "对目标造成一次测试大招伤害";

        private readonly struct ExpectedDefaults
        {
            public readonly double CritRate;
            public readonly double CritResist;
            public readonly double BlockRate;
            public readonly double PierceRate;
            public readonly int MaxUltimatePoints;

            public ExpectedDefaults(
                double critRate,
                double critResist,
                double blockRate,
                double pierceRate,
                int maxUltimatePoints)
            {
                CritRate = critRate;
                CritResist = critResist;
                BlockRate = blockRate;
                PierceRate = pierceRate;
                MaxUltimatePoints = maxUltimatePoints;
            }
        }

        private static ExpectedDefaults GetExpectedDefaults(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return new ExpectedDefaults(0.05, 0.20, 0.25, 0.05, 5);
                case RoleType.DPS:
                    return new ExpectedDefaults(0.20, 0.05, 0.05, 0.20, 6);
                case RoleType.Balanced:
                    return new ExpectedDefaults(0.12, 0.12, 0.12, 0.12, 5);
                case RoleType.Speedster:
                    return new ExpectedDefaults(0.15, 0.10, 0.08, 0.25, 4);
                default:
                    throw new ArgumentOutOfRangeException(nameof(roleType), roleType, "Unsupported RoleType.");
            }
        }

        private static CharacterDefinition CreateDefinition(
            RoleType roleType,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            string unitId = null)
        {
            return new CharacterDefinition(
                unitId: unitId ?? ("T22_DEF_" + roleType),
                displayName: "T22测试角色",
                title: "测试定位",
                roleType: roleType,
                rarity: RarityTier.OneStar,
                maxHp: 120,
                attack: 25,
                defense: 8,
                speed: 12,
                basicAttackName: BasicAttackName,
                basicAttackDescription: BasicAttackDescription,
                ultimateName: UltimateName,
                ultimateDescription: UltimateDescription,
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty,
                element: ElementType.None,
                basicAttackMultiplier: 1.0,
                ultimateMultiplier: 1.0,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints);
        }

        private static UnitTemplate CreateTemplate(
            RoleType roleType,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            string unitId = null)
        {
            return new UnitTemplate(
                unitId: unitId ?? ("T22_TPL_" + roleType),
                roleType: roleType,
                maxHp: 120,
                attack: 25,
                defense: 8,
                speed: 12,
                rarity: RarityTier.OneStar,
                element: ElementType.None,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePoints: maxUltimatePoints);
        }

        private static CharacterBase CreateDirectUnit(
            RoleType roleType,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null)
        {
            return new CharacterBase(
                roleType: roleType,
                teamSide: TeamSide.Player,
                slotIndex: 1,
                randomSource: null,
                instanceId: "T22_UNIT_" + roleType,
                maxHpOverride: 120,
                attackOverride: 25,
                defenseOverride: 8,
                speedOverride: 12,
                profile: null,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static void AssertStats(
            ICharacterBase unit,
            double critRate,
            double critResist,
            double blockRate,
            double pierceRate,
            int maxUltimatePoints,
            string context)
        {
            Assert.IsNotNull(unit, context);
            Assert.AreEqual(critRate, unit.CritRate, context + " :: CritRate");
            Assert.AreEqual(critResist, unit.CritResist, context + " :: CritResist");
            Assert.AreEqual(blockRate, unit.BlockRate, context + " :: BlockRate");
            Assert.AreEqual(pierceRate, unit.PierceRate, context + " :: PierceRate");
            Assert.AreEqual(maxUltimatePoints, unit.MaxUltimatePoints, context + " :: MaxUltimatePoints");
        }

        private static void AssertStats(
            ICharacterBase unit,
            ExpectedDefaults expected,
            string context)
        {
            AssertStats(
                unit,
                expected.CritRate,
                expected.CritResist,
                expected.BlockRate,
                expected.PierceRate,
                expected.MaxUltimatePoints,
                context);
        }

        private static void AssertDefinitionOverrides(
            CharacterDefinition definition,
            double? critRate,
            double? critResist,
            double? blockRate,
            double? pierceRate,
            int? maxUltimatePoints,
            string context)
        {
            Assert.IsNotNull(definition, context);
            Assert.AreEqual(critRate, definition.CritRate, context + " :: def.CritRate");
            Assert.AreEqual(critResist, definition.CritResist, context + " :: def.CritResist");
            Assert.AreEqual(blockRate, definition.BlockRate, context + " :: def.BlockRate");
            Assert.AreEqual(pierceRate, definition.PierceRate, context + " :: def.PierceRate");
            Assert.AreEqual(maxUltimatePoints, definition.MaxUltimatePoints, context + " :: def.MaxUltimatePoints");
        }

        private static void AssertTemplateOverrides(
            UnitTemplate template,
            double? critRate,
            double? critResist,
            double? blockRate,
            double? pierceRate,
            int? maxUltimatePoints,
            string context)
        {
            Assert.IsNotNull(template, context);
            Assert.AreEqual(critRate, template.CritRate, context + " :: tpl.CritRate");
            Assert.AreEqual(critResist, template.CritResist, context + " :: tpl.CritResist");
            Assert.AreEqual(blockRate, template.BlockRate, context + " :: tpl.BlockRate");
            Assert.AreEqual(pierceRate, template.PierceRate, context + " :: tpl.PierceRate");
            Assert.AreEqual(maxUltimatePoints, template.MaxUltimatePoints, context + " :: tpl.MaxUltimatePoints");
        }

        private static void AssertThrowsOutOfRange(Action action, string expectedParamName, string context)
        {
            ArgumentOutOfRangeException ex = Assert.Throws<ArgumentOutOfRangeException>(() => action(), context);
            Assert.AreEqual(expectedParamName, ex.ParamName, context + " :: ParamName");
        }

        // ==================================================================
        // Part 1: 全部 null 时与职业默认 100% 一致
        // ==================================================================

        [Test]
        public void Defaults_AllNullOverrides_MatchRoleAttributeTemplatesAcrossAllRoles()
        {
            foreach (RoleType role in new[]
                     {
                         RoleType.Tank,
                         RoleType.DPS,
                         RoleType.Balanced,
                         RoleType.Speedster
                     })
            {
                ExpectedDefaults expected = GetExpectedDefaults(role);

                Assert.AreEqual(expected.CritRate, CharacterBase.GetDefaultCritRate(role), role + " :: GetDefaultCritRate");
                Assert.AreEqual(expected.CritResist, CharacterBase.GetDefaultCritResist(role), role + " :: GetDefaultCritResist");
                Assert.AreEqual(expected.BlockRate, CharacterBase.GetDefaultBlockRate(role), role + " :: GetDefaultBlockRate");
                Assert.AreEqual(expected.PierceRate, CharacterBase.GetDefaultPierceRate(role), role + " :: GetDefaultPierceRate");
                Assert.AreEqual(expected.MaxUltimatePoints, CharacterBase.GetDefaultMaxUltimatePoints(role), role + " :: GetDefaultMaxUltimatePoints");

                // 1) CharacterBase 构造函数：显式传 null 与省略均回退职业默认
                CharacterBase directExplicitNull = CreateDirectUnit(
                    role,
                    critRate: null,
                    critResist: null,
                    blockRate: null,
                    pierceRate: null,
                    maxUltimatePoints: null);
                AssertStats(directExplicitNull, expected, role + " :: direct explicit null");

                CharacterBase directOmitted = new CharacterBase(
                    role,
                    TeamSide.Player,
                    1,
                    maxHpOverride: 120,
                    attackOverride: 25,
                    defenseOverride: 8,
                    speedOverride: 12);
                AssertStats(directOmitted, expected, role + " :: direct omitted");

                // 2) CharacterDefinition：全部 null -> UnitTemplate null -> CharacterBase 职业默认
                CharacterDefinition definition = CreateDefinition(role);
                AssertDefinitionOverrides(definition, null, null, null, null, null, role + " :: definition defaults");

                UnitTemplate templateFromDefinition = definition.ToUnitTemplate();
                Assert.AreEqual(role, templateFromDefinition.RoleType, role + " :: template role");
                AssertTemplateOverrides(
                    templateFromDefinition,
                    null,
                    null,
                    null,
                    null,
                    null,
                    role + " :: template from definition defaults");

                CharacterBase unitFromDefinition = CharacterBase.FromTemplate(
                    templateFromDefinition,
                    TeamSide.Player,
                    1);
                AssertStats(unitFromDefinition, expected, role + " :: unit from definition defaults");

                // 3) UnitTemplate 直接构造（旧签名，不传可选覆写参数）
                UnitTemplate legacyTemplate = new UnitTemplate(
                    "T22_LEGACY_" + role,
                    role,
                    120,
                    25,
                    8,
                    12);
                AssertTemplateOverrides(legacyTemplate, null, null, null, null, null, role + " :: legacy template");
                AssertStats(
                    CharacterBase.FromTemplate(legacyTemplate, TeamSide.Player, 1),
                    expected,
                    role + " :: unit from legacy template");

                // 4) 旧工厂方法默认不覆写
                CharacterDefinition factoryDefinition = CreateFactoryDefinition(role);
                AssertDefinitionOverrides(
                    factoryDefinition,
                    null,
                    null,
                    null,
                    null,
                    null,
                    role + " :: factory definition defaults");
                AssertStats(
                    CharacterBase.FromTemplate(factoryDefinition.ToUnitTemplate(), TeamSide.Player, 1),
                    expected,
                    role + " :: unit from factory defaults");
            }
        }

        // ==================================================================
        // Part 2: 显式传入全部 5 项覆写值完整透传并精确生效
        // ==================================================================

        [Test]
        public void AllFiveOverrides_DefinitionToTemplateToCharacterBase_PassThroughExactly()
        {
            var cases = new (RoleType Role, double CritRate, double CritResist, double BlockRate, double PierceRate, int MaxUltimatePoints)[]
            {
                (RoleType.Tank, 0.41, 0.31, 0.21, 0.11, 2),
                (RoleType.DPS, 0.33, 0.44, 0.55, 0.66, 9),
                (RoleType.Balanced, 0.0, 1.0, 0.0, 1.0, 1),
                (RoleType.Speedster, 0.9, 0.1, 0.8, 0.2, 7)
            };

            foreach (var c in cases)
            {
                string context = c.Role.ToString();
                CharacterDefinition definition = CreateDefinition(
                    c.Role,
                    critRate: c.CritRate,
                    critResist: c.CritResist,
                    blockRate: c.BlockRate,
                    pierceRate: c.PierceRate,
                    maxUltimatePoints: c.MaxUltimatePoints);

                AssertDefinitionOverrides(
                    definition,
                    c.CritRate,
                    c.CritResist,
                    c.BlockRate,
                    c.PierceRate,
                    c.MaxUltimatePoints,
                    context + " :: definition props");

                UnitTemplate template = definition.ToUnitTemplate();
                Assert.AreEqual(c.Role, template.RoleType, context + " :: template role");
                AssertTemplateOverrides(
                    template,
                    c.CritRate,
                    c.CritResist,
                    c.BlockRate,
                    c.PierceRate,
                    c.MaxUltimatePoints,
                    context + " :: template props");

                CharacterBase fromTemplate = CharacterBase.FromTemplate(template, TeamSide.Player, 1);
                AssertStats(
                    fromTemplate,
                    c.CritRate,
                    c.CritResist,
                    c.BlockRate,
                    c.PierceRate,
                    c.MaxUltimatePoints,
                    context + " :: FromTemplate unit");

                CharacterBase direct = CreateDirectUnit(
                    c.Role,
                    critRate: c.CritRate,
                    critResist: c.CritResist,
                    blockRate: c.BlockRate,
                    pierceRate: c.PierceRate,
                    maxUltimatePoints: c.MaxUltimatePoints);
                AssertStats(
                    direct,
                    c.CritRate,
                    c.CritResist,
                    c.BlockRate,
                    c.PierceRate,
                    c.MaxUltimatePoints,
                    context + " :: direct ctor unit");
            }
        }

        [Test]
        public void AllFiveOverrides_FactoryMethod_PassThroughAndDriveUltimatePointsClamp()
        {
            CharacterDefinition definition = CharacterDefinition.CreateDps(
                unitId: "T22_F_DPS",
                displayName: "测试主攻",
                title: "测试",
                rarity: RarityTier.TwoStar,
                maxHp: 120,
                attack: 25,
                defense: 8,
                speed: 12,
                basicAttackName: BasicAttackName,
                basicAttackDescription: BasicAttackDescription,
                ultimateName: UltimateName,
                ultimateDescription: UltimateDescription,
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty,
                critRate: 0.37,
                critResist: 0.27,
                blockRate: 0.17,
                pierceRate: 0.47,
                maxUltimatePoints: 9);

            AssertDefinitionOverrides(definition, 0.37, 0.27, 0.17, 0.47, 9, "CreateDps props");
            UnitTemplate template = definition.ToUnitTemplate();
            AssertTemplateOverrides(template, 0.37, 0.27, 0.17, 0.47, 9, "CreateDps template");

            CharacterBase unit = CharacterBase.FromTemplate(template, TeamSide.Player, 1);
            AssertStats(unit, 0.37, 0.27, 0.17, 0.47, 9, "CreateDps unit");

            // 大招上限覆写实际驱动点数钳制与就绪判定（不再被 DPS 默认 6 截断）
            Assert.AreEqual(8, unit.GainUltimatePoints(8));
            Assert.IsFalse(unit.IsUltimateReady);
            Assert.AreEqual(1, unit.GainUltimatePoints(5), "Should fill remaining 1 point up to overridden cap 9.");
            Assert.AreEqual(9, unit.CurrentUltimatePoints);
            Assert.IsTrue(unit.IsUltimateReady);
            Assert.AreEqual(0, unit.GainUltimatePoints(3), "Must not overflow past overridden cap.");
        }

        // ==================================================================
        // Part 3: 部分覆写与回退
        // ==================================================================

        [Test]
        public void PartialOverrides_OnlyOverriddenItemsTakeEffect_RestFallBackToRoleDefaults()
        {
            // 1) 定义层仅改 critRate 与 maxUltimatePoints（DPS）
            CharacterDefinition dpsDefinition = CreateDefinition(
                RoleType.DPS,
                critRate: 0.45,
                maxUltimatePoints: 9);
            AssertDefinitionOverrides(dpsDefinition, 0.45, null, null, null, 9, "DPS partial definition");

            UnitTemplate dpsTemplate = dpsDefinition.ToUnitTemplate();
            AssertTemplateOverrides(dpsTemplate, 0.45, null, null, null, 9, "DPS partial template");

            CharacterBase dpsUnit = CharacterBase.FromTemplate(dpsTemplate, TeamSide.Player, 1);
            AssertStats(dpsUnit, 0.45, 0.05, 0.05, 0.20, 9, "DPS partial unit");

            // 2) UnitTemplate 层仅改 blockRate（Tank）
            UnitTemplate tankTemplate = CreateTemplate(
                RoleType.Tank,
                critRate: null,
                critResist: null,
                blockRate: 0.77,
                pierceRate: null,
                maxUltimatePoints: null);
            AssertTemplateOverrides(tankTemplate, null, null, 0.77, null, null, "Tank partial template");
            CharacterBase tankUnit = CharacterBase.FromTemplate(tankTemplate, TeamSide.Player, 1);
            AssertStats(tankUnit, 0.05, 0.20, 0.77, 0.05, 5, "Tank partial unit");

            // 3) CharacterBase 直接构造仅改 critResist 与 pierceRate（Speedster）
            CharacterBase speedsterUnit = CreateDirectUnit(
                RoleType.Speedster,
                critResist: 0.0,
                pierceRate: 0.99);
            AssertStats(speedsterUnit, 0.15, 0.0, 0.08, 0.99, 4, "Speedster partial unit");

            // 4) 逐项单独覆写，其余四项保持职业默认（DPS）
            AssertStats(
                CharacterBase.FromTemplate(
                    CreateDefinition(RoleType.DPS, critRate: 0.88).ToUnitTemplate(),
                    TeamSide.Player,
                    1),
                0.88,
                0.05,
                0.05,
                0.20,
                6,
                "only critRate");

            AssertStats(
                CharacterBase.FromTemplate(
                    CreateDefinition(RoleType.DPS, critResist: 0.88).ToUnitTemplate(),
                    TeamSide.Player,
                    1),
                0.20,
                0.88,
                0.05,
                0.20,
                6,
                "only critResist");

            AssertStats(
                CharacterBase.FromTemplate(
                    CreateDefinition(RoleType.DPS, blockRate: 0.88).ToUnitTemplate(),
                    TeamSide.Player,
                    1),
                0.20,
                0.05,
                0.88,
                0.20,
                6,
                "only blockRate");

            AssertStats(
                CharacterBase.FromTemplate(
                    CreateDefinition(RoleType.DPS, pierceRate: 0.88).ToUnitTemplate(),
                    TeamSide.Player,
                    1),
                0.20,
                0.05,
                0.05,
                0.88,
                6,
                "only pierceRate");

            AssertStats(
                CharacterBase.FromTemplate(
                    CreateDefinition(RoleType.DPS, maxUltimatePoints: 3).ToUnitTemplate(),
                    TeamSide.Player,
                    1),
                0.20,
                0.05,
                0.05,
                0.20,
                3,
                "only maxUltimatePoints");
        }

        // ==================================================================
        // Part 4: 非法值校验
        // ==================================================================

        [Test]
        public void InvalidProbabilityAndUltimateCap_ThrowAcrossDefinitionTemplateAndCharacterBase()
        {
            double[] invalidProbabilities =
            {
                -0.0001,
                -1.0,
                1.0001,
                2.0,
                double.NaN,
                double.PositiveInfinity,
                double.NegativeInfinity
            };

            foreach (double invalid in invalidProbabilities)
            {
                string label = invalid.ToString(System.Globalization.CultureInfo.InvariantCulture);

                // CharacterDefinition
                AssertThrowsOutOfRange(
                    () => CreateDefinition(RoleType.DPS, critRate: invalid),
                    "critRate",
                    "definition critRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDefinition(RoleType.DPS, critResist: invalid),
                    "critResist",
                    "definition critResist=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDefinition(RoleType.DPS, blockRate: invalid),
                    "blockRate",
                    "definition blockRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDefinition(RoleType.DPS, pierceRate: invalid),
                    "pierceRate",
                    "definition pierceRate=" + label);

                // UnitTemplate
                AssertThrowsOutOfRange(
                    () => CreateTemplate(RoleType.Tank, critRate: invalid),
                    "critRate",
                    "template critRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateTemplate(RoleType.Tank, critResist: invalid),
                    "critResist",
                    "template critResist=" + label);
                AssertThrowsOutOfRange(
                    () => CreateTemplate(RoleType.Tank, blockRate: invalid),
                    "blockRate",
                    "template blockRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateTemplate(RoleType.Tank, pierceRate: invalid),
                    "pierceRate",
                    "template pierceRate=" + label);

                // CharacterBase
                AssertThrowsOutOfRange(
                    () => CreateDirectUnit(RoleType.DPS, critRate: invalid),
                    "critRate",
                    "unit critRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDirectUnit(RoleType.DPS, critResist: invalid),
                    "critResist",
                    "unit critResist=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDirectUnit(RoleType.DPS, blockRate: invalid),
                    "blockRate",
                    "unit blockRate=" + label);
                AssertThrowsOutOfRange(
                    () => CreateDirectUnit(RoleType.DPS, pierceRate: invalid),
                    "pierceRate",
                    "unit pierceRate=" + label);
            }

            // 大招点数上限 <= 0
            foreach (int invalidCap in new[] { 0, -1, -99 })
            {
                AssertThrowsOutOfRange(
                    () => CreateDefinition(RoleType.DPS, maxUltimatePoints: invalidCap),
                    "maxUltimatePoints",
                    "definition maxUltimatePoints=" + invalidCap);
                AssertThrowsOutOfRange(
                    () => CreateTemplate(RoleType.DPS, maxUltimatePoints: invalidCap),
                    "maxUltimatePoints",
                    "template maxUltimatePoints=" + invalidCap);
                AssertThrowsOutOfRange(
                    () => CreateDirectUnit(RoleType.DPS, maxUltimatePoints: invalidCap),
                    "maxUltimatePointsOverride",
                    "unit maxUltimatePointsOverride=" + invalidCap);
            }

            // 工厂方法共享同一校验
            AssertThrowsOutOfRange(
                () => CreateFactoryDefinition(
                    RoleType.DPS,
                    critRate: 1.5,
                    maxUltimatePoints: 0),
                "critRate",
                "CreateDps invalid critRate");
            AssertThrowsOutOfRange(
                () => CreateFactoryDefinition(
                    RoleType.Tank,
                    maxUltimatePoints: 0),
                "maxUltimatePoints",
                "CreateTank invalid maxUltimatePoints");

            // 边界合法值：0 / 1 概率与上限 1 均可通过并在三层生效
            CharacterDefinition boundaryDefinition = CreateDefinition(
                RoleType.DPS,
                critRate: 0.0,
                critResist: 1.0,
                blockRate: 0.0,
                pierceRate: 1.0,
                maxUltimatePoints: 1);
            AssertDefinitionOverrides(boundaryDefinition, 0.0, 1.0, 0.0, 1.0, 1, "boundary definition");
            UnitTemplate boundaryTemplate = boundaryDefinition.ToUnitTemplate();
            AssertTemplateOverrides(boundaryTemplate, 0.0, 1.0, 0.0, 1.0, 1, "boundary template");
            AssertStats(
                CharacterBase.FromTemplate(boundaryTemplate, TeamSide.Player, 1),
                0.0, 1.0, 0.0, 1.0, 1, "boundary unit from template");
            AssertStats(
                CreateDirectUnit(RoleType.DPS, 0.0, 1.0, 0.0, 1.0, 1),
                0.0, 1.0, 0.0, 1.0, 1, "boundary direct unit");

            // FromTemplate 空模板保护
            Assert.Throws<ArgumentNullException>(() => CharacterBase.FromTemplate(null, TeamSide.Player, 1));
        }

        // ==================================================================
        // Part 5: UI 数值一致性
        // ==================================================================

        [Test]
        public void UI_CharacterInfoPageView_StatsSummary_ShowsResolvedOverrideAndDefaultStats()
        {
            // 全量覆写
            CharacterDefinition overriddenDefinition = CreateDefinition(
                RoleType.DPS,
                critRate: 0.30,
                critResist: 0.40,
                blockRate: 0.25,
                pierceRate: 0.50,
                maxUltimatePoints: 8,
                unitId: "T22_UI_DPS");
            string overriddenSummary = CharacterInfoPageView.BuildStatsSummaryText(
                overriddenDefinition.ToUnitTemplate(),
                overriddenDefinition.ToCharacterProfile());

            StringAssert.Contains("暴击率：30%", overriddenSummary);
            StringAssert.Contains("防暴率：40%", overriddenSummary);
            StringAssert.Contains("格挡率：25%", overriddenSummary);
            StringAssert.Contains("破击率：50%", overriddenSummary);
            StringAssert.Contains("【星律】：8", overriddenSummary);

            // 全部 null：展示职业默认
            CharacterDefinition defaultDefinition = CreateDefinition(RoleType.DPS, unitId: "T22_UI_DEFAULT");
            string defaultSummary = CharacterInfoPageView.BuildStatsSummaryText(
                defaultDefinition.ToUnitTemplate(),
                defaultDefinition.ToCharacterProfile());
            StringAssert.Contains("暴击率：20%", defaultSummary);
            StringAssert.Contains("防暴率：5%", defaultSummary);
            StringAssert.Contains("格挡率：5%", defaultSummary);
            StringAssert.Contains("破击率：20%", defaultSummary);
            StringAssert.Contains("【星律】：6", defaultSummary);

            // 部分覆写 + 小数百分比格式化（0.125 -> 12.5%）
            CharacterDefinition partialDefinition = CreateDefinition(
                RoleType.Tank,
                critRate: 0.125,
                maxUltimatePoints: 7,
                unitId: "T22_UI_PARTIAL");
            string partialSummary = CharacterInfoPageView.BuildStatsSummaryText(
                partialDefinition.ToUnitTemplate(),
                partialDefinition.ToCharacterProfile());
            StringAssert.Contains("暴击率：12.5%", partialSummary);
            StringAssert.Contains("防暴率：20%", partialSummary);
            StringAssert.Contains("格挡率：25%", partialSummary);
            StringAssert.Contains("破击率：5%", partialSummary);
            StringAssert.Contains("【星律】：7", partialSummary);

            Assert.AreEqual("12.5%", CharacterInfoPageView.FormatRatePercent(0.125));
            Assert.AreEqual("30%", CharacterInfoPageView.FormatRatePercent(0.30));
            Assert.AreEqual(string.Empty, CharacterInfoPageView.BuildStatsSummaryText(null, null));
        }

        [Test]
        public void UI_UnitHoverTooltipView_BuildUnitStatsLine_ShowsFinalRuntimeOverrideStats()
        {
            // 全量覆写：悬停属性行读取运行时单位最终生效值
            CharacterDefinition overriddenDefinition = CreateDefinition(
                RoleType.Tank,
                critRate: 0.30,
                critResist: 0.40,
                blockRate: 0.25,
                pierceRate: 0.50,
                maxUltimatePoints: 8,
                unitId: "T22_TIP_TANK");
            CharacterBase overriddenUnit = CharacterBase.FromTemplate(
                overriddenDefinition.ToUnitTemplate(),
                TeamSide.Player,
                1);

            string expectedWithShield =
                "HP 95/120  |  星御 30  |  ATK 25  |  DEF 8  |  SPD 12\n"
                + "暴击 30%  |  防暴 40%  |  格挡 25%  |  破击 50%  |  星频/星律 0/8";
            Assert.AreEqual(
                expectedWithShield,
                UnitHoverTooltipView.BuildUnitStatsLine(overriddenUnit, displayHp: 95, displayMaxHp: 120, displayShield: 30));

            // 无护盾时不显示护盾段；大招点数与覆写上限同步刷新
            Assert.AreEqual(8, overriddenUnit.GainUltimatePoints(8));
            string expectedReady =
                "HP 120/120  |  ATK 25  |  DEF 8  |  SPD 12\n"
                + "暴击 30%  |  防暴 40%  |  格挡 25%  |  破击 50%  |  星频/星律 8/8";
            Assert.AreEqual(
                expectedReady,
                UnitHoverTooltipView.BuildUnitStatsLine(overriddenUnit, displayHp: 120, displayMaxHp: 120));

            // 全部 null：悬停行展示职业默认
            CharacterDefinition defaultDefinition = CreateDefinition(RoleType.DPS, unitId: "T22_TIP_DPS");
            CharacterBase defaultUnit = CharacterBase.FromTemplate(
                defaultDefinition.ToUnitTemplate(),
                TeamSide.Player,
                1);
            string defaultLine = UnitHoverTooltipView.BuildUnitStatsLine(defaultUnit, displayHp: 120, displayMaxHp: 120);
            Assert.AreEqual(
                "HP 120/120  |  ATK 25  |  DEF 8  |  SPD 12\n"
                + "暴击 20%  |  防暴 5%  |  格挡 5%  |  破击 20%  |  星频/星律 0/6",
                defaultLine);

            // 部分覆写：仅覆盖项变化，其余走职业默认
            CharacterBase partialUnit = CreateDirectUnit(
                RoleType.Speedster,
                critResist: 0.35,
                maxUltimatePoints: 3);
            Assert.AreEqual(
                "HP 100/100  |  星御 12  |  ATK 25  |  DEF 8  |  SPD 12\n"
                + "暴击 15%  |  防暴 35%  |  格挡 8%  |  破击 25%  |  星频/星律 0/3",
                UnitHoverTooltipView.BuildUnitStatsLine(partialUnit, displayHp: 100, displayMaxHp: 100, displayShield: 12));

            Assert.AreEqual(string.Empty, UnitHoverTooltipView.BuildUnitStatsLine(null, 10, 10));
        }

        // ==================================================================
        // Part 6: 向后兼容与不可变更新
        // ==================================================================

        [Test]
        public void BackwardCompatibility_LegacySignaturesAndImmutableUpdates_PreserveOverrides()
        {
            // 旧位置参数构造仍可编译运行，默认走职业模板
            CharacterBase legacyPositional = new CharacterBase(
                RoleType.DPS,
                TeamSide.Player,
                1,
                null,
                "T22_LEGACY_POS",
                100,
                30,
                8,
                12);
            Assert.AreEqual("T22_LEGACY_POS", legacyPositional.InstanceId);
            AssertStats(legacyPositional, GetExpectedDefaults(RoleType.DPS), "legacy positional unit");

            // 不可变更新保留 5 项覆写
            CharacterDefinition definition = CreateDefinition(
                RoleType.DPS,
                critRate: 0.33,
                critResist: 0.44,
                blockRate: 0.55,
                pierceRate: 0.66,
                maxUltimatePoints: 9);

            CharacterDefinition withStats = definition.WithStats(200, 40, 12, 16);
            Assert.AreEqual(200, withStats.MaxHp);
            AssertDefinitionOverrides(withStats, 0.33, 0.44, 0.55, 0.66, 9, "WithStats overrides");

            CharacterDefinition withRarity = withStats.WithRarity(RarityTier.ThreeStar);
            Assert.AreEqual(RarityTier.ThreeStar, withRarity.Rarity);
            AssertDefinitionOverrides(withRarity, 0.33, 0.44, 0.55, 0.66, 9, "WithRarity overrides");

            CharacterDefinition withElement = withRarity.WithElement(ElementType.Pyro);
            Assert.AreEqual(ElementType.Pyro, withElement.Element);
            AssertDefinitionOverrides(withElement, 0.33, 0.44, 0.55, 0.66, 9, "WithElement overrides");

            UnitTemplate finalTemplate = withElement.ToUnitTemplate();
            Assert.AreEqual(200, finalTemplate.MaxHp);
            Assert.AreEqual(ElementType.Pyro, finalTemplate.Element);
            AssertTemplateOverrides(finalTemplate, 0.33, 0.44, 0.55, 0.66, 9, "final template overrides");
            AssertStats(
                CharacterBase.FromTemplate(finalTemplate, TeamSide.Player, 1),
                0.33, 0.44, 0.55, 0.66, 9, "final unit overrides");
        }

        private static CharacterDefinition CreateFactoryDefinition(
            RoleType roleType,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return CharacterDefinition.CreateTank(
                        "T22_F_TANK",
                        "测试坦克",
                        "测试",
                        RarityTier.OneStar,
                        180,
                        18,
                        16,
                        8,
                        BasicAttackName,
                        BasicAttackDescription,
                        UltimateName,
                        UltimateDescription,
                        string.Empty,
                        string.Empty,
                        critRate: critRate,
                        critResist: critResist,
                        blockRate: blockRate,
                        pierceRate: pierceRate,
                        maxUltimatePoints: maxUltimatePoints);
                case RoleType.Balanced:
                    return CharacterDefinition.CreateBalanced(
                        "T22_F_BALANCED",
                        "测试均衡",
                        "测试",
                        RarityTier.OneStar,
                        140,
                        24,
                        11,
                        11,
                        BasicAttackName,
                        BasicAttackDescription,
                        UltimateName,
                        UltimateDescription,
                        string.Empty,
                        string.Empty,
                        critRate: critRate,
                        critResist: critResist,
                        blockRate: blockRate,
                        pierceRate: pierceRate,
                        maxUltimatePoints: maxUltimatePoints);
                case RoleType.DPS:
                    return CharacterDefinition.CreateDps(
                        "T22_F_DPS",
                        "测试主攻",
                        "测试",
                        RarityTier.OneStar,
                        120,
                        25,
                        8,
                        12,
                        BasicAttackName,
                        BasicAttackDescription,
                        UltimateName,
                        UltimateDescription,
                        string.Empty,
                        string.Empty,
                        critRate: critRate,
                        critResist: critResist,
                        blockRate: blockRate,
                        pierceRate: pierceRate,
                        maxUltimatePoints: maxUltimatePoints);
                case RoleType.Speedster:
                    return CharacterDefinition.CreateSpeedster(
                        "T22_F_SPEEDSTER",
                        "测试速攻",
                        "测试",
                        RarityTier.OneStar,
                        100,
                        22,
                        6,
                        20,
                        BasicAttackName,
                        BasicAttackDescription,
                        UltimateName,
                        UltimateDescription,
                        string.Empty,
                        string.Empty,
                        critRate: critRate,
                        critResist: critResist,
                        blockRate: blockRate,
                        pierceRate: pierceRate,
                        maxUltimatePoints: maxUltimatePoints);
                default:
                    throw new ArgumentOutOfRangeException(nameof(roleType), roleType, "Unsupported RoleType.");
            }
        }
    }
}
