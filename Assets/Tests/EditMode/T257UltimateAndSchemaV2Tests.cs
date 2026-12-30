using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T25.7 EditMode 验收测试：
    /// 1) Schema v2 DTO / JSON 往返解析一致性（ultimate.effects / passive.effects / 根 effects 全字段保留）
    ///    与 v1 JSON 向后兼容（缺省 effects 为空列表且不报错）；
    /// 2) 【磐岩·黄金】大招【鎏金敕令】结构化效果：
    ///    a) 命中读取 Geo 元素附着，命中水/火/雷/冻结目标触发【结晶】并产生结晶护盾；
    ///    b) 无条件使下一位拥有【主攻被动】/【速攻被动】的存活友军获得【点数储备】与【连携】；
    ///    c) 无条件使自身获得【灵盾-50】与【集中-全体】（护盾掉完后自动取消【集中】）；
    ///    d) 场上无符合条件的友军时静默跳过不抛异常。
    /// </summary>
    [TestFixture]
    public sealed class T257UltimateAndSchemaV2Tests
    {
        private const string PanYanUnitId = "星灵_磐岩黄金";

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static CharacterBase CreateUnitFromDefinition(
            CharacterDefinition def,
            TeamSide side,
            int slot)
        {
            return new CharacterBase(
                roleType: def.RoleType,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: def.UnitId,
                maxHpOverride: def.MaxHp,
                attackOverride: def.Attack,
                defenseOverride: def.Defense,
                speedOverride: def.Speed,
                profile: def.ToCharacterProfile(),
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        private static CharacterDefinition GetPanYanDefinition()
        {
            Assert.IsTrue(
                CharacterTemplateCatalog.Default.TryGetDefinition(PanYanUnitId, out CharacterDefinition def),
                "默认模板目录应包含 星灵_磐岩黄金。");
            return def;
        }

        private static CharacterBase CreatePanYan(TeamSide side, int slot)
        {
            return CreateUnitFromDefinition(GetPanYanDefinition(), side, slot);
        }

        private static CharacterBase CreateSimpleUnit(
            string id,
            RoleType roleType,
            TeamSide side,
            int slot,
            int hp = 5000,
            int atk = 0,
            int def = 0,
            int spd = 1,
            CharacterProfile profile = null,
            int? maxUltimatePoints = null)
        {
            return new CharacterBase(
                roleType: roleType,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static CharacterProfile CreateSimpleProfile(string passiveRoleLayer, string persistentLayer = "")
        {
            return new CharacterProfile(
                displayName: "T257 测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: "普通攻击。",
                ultimateName: "测试大招",
                ultimateDescription: "测试大招。",
                passiveRoleLayer: passiveRoleLayer,
                passivePersistentLayer: persistentLayer,
                passiveTriggerLayer: string.Empty);
        }

        private static BattlePipeline CreateAutoUltimatePipeline(int seed = 257)
        {
            return new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(seed),
                ultimateHook: null,
                enableAutoUltimate: true);
        }

        private static List<BattleActionRecord> CollectActions(BattlePipeline pipeline, string actorId)
        {
            var records = new List<BattleActionRecord>();
            pipeline.ActionExecuted += record =>
            {
                if (record != null && string.Equals(record.ActorId, actorId, StringComparison.Ordinal))
                {
                    records.Add(record);
                }
            };
            return records;
        }

        private static void AssertEffectListsEqual(
            IReadOnlyList<CharacterEffectEntryDto> expected,
            IReadOnlyList<CharacterEffectEntryDto> actual,
            string context)
        {
            Assert.IsNotNull(actual, context + " effects 不应为 null。");
            Assert.AreEqual(expected.Count, actual.Count, context + " effects 数量不一致。");
            for (int i = 0; i < expected.Count; i++)
            {
                CharacterEffectEntryDto e = expected[i];
                CharacterEffectEntryDto a = actual[i];
                Assert.AreEqual(e.Trigger, a.Trigger, $"{context}[{i}].trigger");
                Assert.AreEqual(e.Condition, a.Condition, $"{context}[{i}].condition");
                Assert.AreEqual(e.Target, a.Target, $"{context}[{i}].target");
                Assert.AreEqual(e.Effect, a.Effect, $"{context}[{i}].effect");
                Assert.AreEqual(e.Value, a.Value, $"{context}[{i}].value");
                Assert.AreEqual(e.Element, a.Element, $"{context}[{i}].element");
                CollectionAssert.AreEqual(
                    e.Keywords.ToArray(),
                    a.Keywords.ToArray(),
                    $"{context}[{i}].keywords");
            }
        }

        private static void AssertCrystallizeAgainst(
            ElementType baseElement,
            bool freezeTarget)
        {
            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 4); // 中排（Col == 1），不触发【金盾鎏辉】
            panYan.ApplyPointReserve();

            CharacterBase enemy = CreateSimpleUnit("T257_CZ_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);
            if (freezeTarget)
            {
                enemy.ApplyFreeze();
            }
            else
            {
                enemy.ApplyElementAttachment(baseElement);
            }

            BattlePipeline pipeline = CreateAutoUltimatePipeline();
            List<BattleActionRecord> panYanActions = CollectActions(pipeline, PanYanUnitId);
            ElementType targetAttachedAfterReaction = ElementType.None;
            bool targetFrozenAfterReaction = false;
            pipeline.ActionExecuted += record =>
            {
                if (record != null && string.Equals(record.ActorId, PanYanUnitId, StringComparison.Ordinal))
                {
                    targetAttachedAfterReaction = enemy.AttachedElement;
                    targetFrozenAfterReaction = enemy.IsFrozen;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { panYan }, new ICharacterBase[] { enemy });

            Assert.AreEqual(0, panYan.CurrentShield, "中排开局不应拥有护盾。");
            Assert.IsTrue(pipeline.StepRound(), "场景推进失败：" + baseElement + " frozen=" + freezeTarget);
            Assert.AreEqual(1, panYanActions.Count, "磐岩·黄金本回合应仅出手 1 次。");

            BattleActionRecord main = panYanActions[0];
            string scenario = baseElement + " frozen=" + freezeTarget;
            Assert.IsTrue(main.IsUltimate, "持有【点数储备】应释放大招：" + scenario);
            Assert.AreEqual(ElementType.Geo, main.AttachedElement, "大招命中应按结构化效果读取 Geo 元素：" + scenario);
            Assert.AreEqual(ElementReactionType.Crystallize, main.ReactionType, "岩命中水/火/雷/冻结目标应触发【结晶】：" + scenario);
            Assert.IsTrue(main.TriggerTags.Contains("结晶"), "主命中标签应包含【结晶】：" + scenario);
            if (freezeTarget)
            {
                Assert.IsTrue(targetFrozenAfterReaction, "T82 结晶不应清除目标原有【冻结】：" + scenario);
            }
            else
            {
                Assert.AreEqual(baseElement, targetAttachedAfterReaction, "T82 结晶不应清除目标原有元素附着：" + scenario);
            }

            Assert.Greater(panYan.CurrentShield, 0, "【结晶】应产生结晶护盾：" + scenario);
            BattleCombatEvent shieldEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.TargetId == PanYanUnitId
                && e.ReactionType == ElementReactionType.Crystallize
                && e.TriggerTags.Contains("结晶护盾"));
            Assert.IsNotNull(shieldEvent, "事件流应记录结晶护盾 BuffTriggered：" + scenario);
            Assert.Greater(shieldEvent.FinalAmount, 0, "结晶护盾数值应大于 0：" + scenario);
            // 大招后置无条件【灵盾-50】（392 * 50% = 196）会在结晶护盾（事件快照值）之上继续叠加
            Assert.AreEqual(shieldEvent.ShieldAmount + 196, panYan.CurrentShield, "结晶护盾后应再叠加【灵盾-50】(196)：" + scenario);
            Assert.GreaterOrEqual(panYan.MaxShield, panYan.CurrentShield, "结晶护盾事件 ShieldMax 不应小于 ShieldAmount：" + scenario);
            Assert.AreEqual(FocusMode.All, panYan.FocusMode, "大招应赋予自身【集中-全体】：" + scenario);
        }

        // ==================================================================
        // Part 1: Schema v2 往返与 v1 向后兼容
        // ==================================================================

        [Test]
        public void SchemaV2_DtoJsonRoundTrip_PreservesUltimatePassiveAndRootEffects()
        {
            var ultimateEffects = new[]
            {
                new CharacterEffectEntryDto(
                    trigger: "OnUltimateHit",
                    target: "PrimaryTarget",
                    effect: "ApplyElementAttachment",
                    element: ElementType.Geo),
                new CharacterEffectEntryDto(
                    trigger: "OnUltimateResolved",
                    target: "NextAliveAllyDpsOrSpeedster",
                    effect: "GrantKeywords",
                    condition: "SelfHasShield",
                    keywords: new[] { "点数储备", "连携" }),
                new CharacterEffectEntryDto(
                    trigger: "OnUltimateResolved",
                    target: "Self",
                    effect: "ApplySpiritShield",
                    condition: "SelfHasNoShield",
                    value: 20)
            };
            var passiveEffects = new[]
            {
                new CharacterEffectEntryDto(
                    trigger: "OnRoundStart",
                    target: "AllAliveAllies",
                    effect: "ApplySpiritShield",
                    condition: "SelfInFrontColumn",
                    value: 15)
            };
            var rootEffects = new[]
            {
                new CharacterEffectEntryDto(
                    trigger: "OnBattleStart",
                    target: "Self",
                    effect: "ApplyHpBoost",
                    value: 100)
            };

            var dto = new CharacterProfileDto(
                unitId: "T257_SchemaV2",
                displayName: "T257 架构测试",
                title: "架构测试",
                roleType: RoleType.Tank,
                rarity: RarityTier.ThreeStar,
                maxHp: 200,
                attack: 20,
                defense: 12,
                speed: 8,
                basicAttack: new BasicAttackDto("测试普攻", "攻击目标。"),
                ultimate: new UltimateDto("测试大招", "测试描述。", 1.0, ultimateEffects),
                passive: new PassiveLayersDto("测试被动", "角色层", "持久层", "触发层", passiveEffects),
                element: ElementType.Geo,
                effects: rootEffects);

            Assert.AreEqual(CharacterProfileDto.CurrentSchemaVersion, dto.SchemaVersion);
            Assert.AreEqual(2, dto.SchemaVersion, "T25.7 当前 Schema 版本应为 2。");
            Assert.AreEqual(3, dto.Ultimate.Effects.Count);
            Assert.AreEqual(1, dto.Passive.Effects.Count);
            Assert.AreEqual(1, dto.Effects.Count);

            string json = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
            StringAssert.Contains("\"schemaVersion\": 2", json);
            StringAssert.Contains("\"effects\"", json);

            CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(json, "T257_SchemaV2.json");
            Assert.AreEqual(dto.SchemaVersion, reparsed.SchemaVersion);
            Assert.AreEqual(dto.UnitId, reparsed.UnitId);
            Assert.AreEqual(dto.DisplayName, reparsed.DisplayName);
            Assert.AreEqual(dto.Element, reparsed.Element);
            AssertEffectListsEqual(dto.Ultimate.Effects, reparsed.Ultimate.Effects, "ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, reparsed.Passive.Effects, "passive");
            AssertEffectListsEqual(dto.Effects, reparsed.Effects, "root");
            Assert.AreEqual(json, CharacterDatabaseJsonLoader.ToJson(reparsed, indented: true), "JSON 往返应为确定性的。");

            CharacterDefinition definition = reparsed.ToCharacterDefinition();
            AssertEffectListsEqual(dto.Ultimate.Effects, definition.UltimateEffects, "definition.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, definition.PassiveEffects, "definition.passive");
            AssertEffectListsEqual(dto.Effects, definition.Effects, "definition.root");

            CharacterProfile profile = definition.ToCharacterProfile();
            AssertEffectListsEqual(dto.Ultimate.Effects, profile.UltimateEffects, "profile.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, profile.PassiveEffects, "profile.passive");
            AssertEffectListsEqual(dto.Effects, profile.Effects, "profile.root");
            Assert.AreEqual(ElementType.Geo, profile.UltimateEffects[0].Element);
            CollectionAssert.AreEqual(new[] { "点数储备", "连携" }, profile.UltimateEffects[1].Keywords.ToArray());
            Assert.AreEqual(20.0, profile.UltimateEffects[2].Value.Value);
        }

        [Test]
        public void SchemaV1_LegacyJsonWithoutEffects_LoadsWithEmptyEffectsAndNoError()
        {
            const string legacyV1Json =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"unitId\": \"T257_LegacyV1\",\n" +
                "  \"displayName\": \"T257 旧版角色\",\n" +
                "  \"title\": \"旧版兼容\",\n" +
                "  \"roleType\": \"DPS\",\n" +
                "  \"maxHp\": 120,\n" +
                "  \"attack\": 30,\n" +
                "  \"defense\": 8,\n" +
                "  \"speed\": 12,\n" +
                "  \"basicAttack\": { \"name\": \"旧普攻\", \"description\": \"攻击目标。\", \"multiplier\": 1 },\n" +
                "  \"ultimate\": { \"name\": \"旧大招\", \"description\": \"旧大招（大招·待实装）。\", \"multiplier\": 1.5 },\n" +
                "  \"passive\": { \"name\": null, \"roleLayer\": null, \"persistentLayer\": \"拥有【伤害提升-10】;\", \"triggerLayer\": \"\" },\n" +
                "  \"customKeywords\": []\n" +
                "}";

            Assert.IsTrue(
                CharacterDatabaseJsonLoader.TryParseProfileDto(legacyV1Json, out CharacterProfileDto dto, out string error, "legacy-v1.json"),
                "v1 JSON 应可无报错加载：" + error);
            Assert.AreEqual(string.Empty, error);
            Assert.AreEqual(1, dto.SchemaVersion);
            Assert.IsNotNull(dto.Ultimate.Effects);
            Assert.IsNotNull(dto.Passive.Effects);
            Assert.IsNotNull(dto.Effects);
            Assert.AreEqual(0, dto.Ultimate.Effects.Count);
            Assert.AreEqual(0, dto.Passive.Effects.Count);
            Assert.AreEqual(0, dto.Effects.Count);

            CharacterDefinition definition = dto.ToCharacterDefinition();
            Assert.AreEqual(0, definition.UltimateEffects.Count);
            Assert.AreEqual(0, definition.PassiveEffects.Count);
            Assert.AreEqual(0, definition.Effects.Count);

            CharacterProfile profile = definition.ToCharacterProfile();
            Assert.AreEqual(0, profile.UltimateEffects.Count);
            Assert.AreEqual(0, profile.PassiveEffects.Count);
            Assert.AreEqual(0, profile.Effects.Count);

            // v1 序列化仍可写出且不伪造 effects 字段
            string reserialized = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
            StringAssert.Contains("\"schemaVersion\": 1", reserialized);
            Assert.IsFalse(reserialized.Contains("\"effects\""));

            // 显式空数组 effects 也应被接受为空列表
            const string legacyV1WithEmptyEffects =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"unitId\": \"T257_LegacyV1EmptyEffects\",\n" +
                "  \"displayName\": \"T257 旧版空效果\",\n" +
                "  \"title\": \"旧版兼容\",\n" +
                "  \"roleType\": \"DPS\",\n" +
                "  \"maxHp\": 120,\n" +
                "  \"attack\": 30,\n" +
                "  \"defense\": 8,\n" +
                "  \"speed\": 12,\n" +
                "  \"basicAttack\": { \"name\": \"旧普攻\", \"description\": \"攻击目标。\", \"multiplier\": 1 },\n" +
                "  \"ultimate\": { \"name\": \"旧大招\", \"description\": \"旧大招（大招·待实装）。\", \"multiplier\": 1.5, \"effects\": [] },\n" +
                "  \"passive\": { \"name\": null, \"roleLayer\": null, \"persistentLayer\": \"\", \"triggerLayer\": \"\", \"effects\": [] },\n" +
                "  \"effects\": [],\n" +
                "  \"customKeywords\": []\n" +
                "}";
            CharacterProfileDto emptyDto = CharacterDatabaseJsonLoader.ParseProfileDto(legacyV1WithEmptyEffects, "legacy-v1-empty.json");
            Assert.AreEqual(0, emptyDto.Ultimate.Effects.Count);
            Assert.AreEqual(0, emptyDto.Passive.Effects.Count);
            Assert.AreEqual(0, emptyDto.Effects.Count);
        }

        // ==================================================================
        // Part 2: 【磐岩·黄金】结构化大招定义校验
        // ==================================================================

        [Test]
        public void PanYanHuangJin_Definition_ExposesStructuredUltimateEffectsAndRuntimeResolvesGeo()
        {
            CharacterDefinition def = GetPanYanDefinition();
            Assert.AreEqual(4, def.UltimateEffects.Count, "【磐岩·黄金】应配置 4 条结构化大招效果。");

            CharacterEffectEntryDto hitEntry = def.UltimateEffects[0];
            Assert.AreEqual("OnUltimateHit", hitEntry.Trigger);
            Assert.AreEqual("PrimaryTarget", hitEntry.Target);
            Assert.AreEqual("ApplyElementAttachment", hitEntry.Effect);
            Assert.AreEqual(ElementType.Geo, hitEntry.Element);
            Assert.IsNull(hitEntry.Condition);

            CharacterEffectEntryDto allyGrant = def.UltimateEffects[1];
            Assert.AreEqual("OnUltimateResolved", allyGrant.Trigger);
            Assert.IsNull(allyGrant.Condition, "【鎏金敕令】友军增益应为无条件触发。");
            Assert.AreEqual("NextAliveAllyDpsOrSpeedster", allyGrant.Target);
            Assert.AreEqual("GrantKeywords", allyGrant.Effect);
            CollectionAssert.AreEqual(new[] { "点数储备", "连携" }, allyGrant.Keywords.ToArray());

            CharacterEffectEntryDto selfShield = def.UltimateEffects[2];
            Assert.AreEqual("OnUltimateResolved", selfShield.Trigger);
            Assert.IsNull(selfShield.Condition, "【鎏金敕令】自身护盾应为无条件触发。");
            Assert.AreEqual("Self", selfShield.Target);
            Assert.AreEqual("ApplySpiritShield", selfShield.Effect);
            Assert.AreEqual(50.0, selfShield.Value.Value);

            CharacterEffectEntryDto selfFocus = def.UltimateEffects[3];
            Assert.AreEqual("OnUltimateResolved", selfFocus.Trigger);
            Assert.IsNull(selfFocus.Condition, "【鎏金敕令】自身【集中-全体】应为无条件触发。");
            Assert.AreEqual("Self", selfFocus.Target);
            Assert.AreEqual("GrantKeywords", selfFocus.Effect);
            CollectionAssert.AreEqual(new[] { "集中-全体" }, selfFocus.Keywords.ToArray());

            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 4);
            var runtime = new CharacterPassiveRuntime();
            Assert.IsTrue(runtime.TryResolveStructuredUltimateAttackElement(panYan, out ElementType element));
            Assert.AreEqual(ElementType.Geo, element);
            Assert.IsTrue(runtime.TryResolveStructuredUltimateMultiplier(panYan, out double multiplier));
            Assert.AreEqual(1.0, multiplier, 1e-12);

            // Resources 磁盘 JSON 必须与内置模板目录的结构化大招效果逐字段一致（防止数据与代码漂移）
            string jsonPath = Path.Combine(
                Application.dataPath,
                "Resources",
                "Data",
                "Characters",
                PanYanUnitId + ".json");
            Assert.IsTrue(File.Exists(jsonPath), "缺少角色 JSON：" + jsonPath);
            CharacterProfileDto diskDto = CharacterDatabaseJsonLoader.ParseProfileDto(
                File.ReadAllText(jsonPath, System.Text.Encoding.UTF8),
                PanYanUnitId + ".json");
            Assert.AreEqual(2, diskDto.SchemaVersion);
            AssertEffectListsEqual(def.UltimateEffects, diskDto.Ultimate.Effects, "disk.ultimate");
            AssertEffectListsEqual(def.UltimateEffects, diskDto.ToCharacterDefinition().UltimateEffects, "disk.definition.ultimate");
            Assert.IsNotNull(diskDto);
            Assert.AreEqual(50.0, diskDto.Ultimate.Effects[2].Value.Value, "JSON 中自身【灵盾-50】value 应为 50。");
            CollectionAssert.AreEqual(new[] { "集中-全体" }, diskDto.Ultimate.Effects[3].Keywords.ToArray());
        }

        // ==================================================================
        // Part 3: 【鎏金敕令】a) 命中 Geo 附着与结晶护盾
        // ==================================================================

        [Test]
        public void PanYanUltimate_HitPlainTarget_ReadsGeoElementWithoutReaction()
        {
            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 4);
            panYan.ApplyPointReserve();
            CharacterBase enemy = CreateSimpleUnit("T257_PLAIN_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreateAutoUltimatePipeline();
            List<BattleActionRecord> panYanActions = CollectActions(pipeline, PanYanUnitId);
            pipeline.Initialize(new ICharacterBase[] { panYan }, new ICharacterBase[] { enemy });
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, panYanActions.Count);

            BattleActionRecord main = panYanActions[0];
            Assert.IsTrue(main.IsUltimate);
            Assert.AreEqual(ElementType.Geo, main.AttachedElement, "大招命中应读取结构化 Geo 附着元素。");
            Assert.AreEqual(ElementReactionType.None, main.ReactionType, "无底元素目标不应触发元素反应。");
            Assert.AreEqual(ElementType.None, enemy.AttachedElement, "岩不可直接附着，目标不应残留附着元素。");
            Assert.IsFalse(pipeline.CombatEvents.Any(e => e.ReactionType == ElementReactionType.Crystallize));
        }

        [Test]
        public void PanYanUltimate_HitsHydroPyroElectroAndFrozenTargets_TriggersCrystallizeAndShield()
        {
            AssertCrystallizeAgainst(ElementType.Hydro, freezeTarget: false);
            AssertCrystallizeAgainst(ElementType.Pyro, freezeTarget: false);
            AssertCrystallizeAgainst(ElementType.Electro, freezeTarget: false);
            AssertCrystallizeAgainst(ElementType.Cryo, freezeTarget: true);
        }

        // ==================================================================
        // Part 4: 【鎏金敕令】b) 有盾分支：友军【点数储备】+ 1 次【连携】
        // ==================================================================

        [Test]
        public void PanYanUltimate_WithShield_FindsNextAllyWithDpsOrSpeedsterPassive_GrantsPointReserveAndSingleAssist()
        {
            string[] qualifyingLayers =
            {
                "拥有【主攻被动】;",
                "拥有【速攻被动】;"
            };

            foreach (string roleLayer in qualifyingLayers)
            {
                CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 1); // 前排第一纵列（Col == 0）
                panYan.ApplyPointReserve();

                // 槽位 2：坦克职业但被动层带【主攻被动】/【速攻被动】，验证明文层判定
                CharacterBase nextAlly = CreateSimpleUnit(
                    "T257_ALLY_NEXT",
                    RoleType.Tank,
                    TeamSide.Player,
                    slot: 2,
                    hp: 500,
                    atk: 30,
                    def: 0,
                    spd: 1,
                    profile: CreateSimpleProfile(roleLayer));
                // 槽位 3：DPS 亦可被选中，但按槽位顺位应排在槽位 2 之后，不应获得本次增益
                CharacterBase laterAlly = CreateSimpleUnit(
                    "T257_ALLY_LATER",
                    RoleType.DPS,
                    TeamSide.Player,
                    slot: 3,
                    hp: 500,
                    atk: 30,
                    def: 0,
                    spd: 1,
                    profile: CreateSimpleProfile("拥有【主攻被动】;"));
                CharacterBase enemy = CreateSimpleUnit("T257_ULT_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 100000, atk: 0, def: 0, spd: 0);

                BattlePipeline pipeline = CreateAutoUltimatePipeline();
                var allActions = new List<BattleActionRecord>();
                pipeline.ActionExecuted += record =>
                {
                    if (record != null)
                    {
                        allActions.Add(record);
                    }
                };
                pipeline.Initialize(new ICharacterBase[] { panYan, nextAlly, laterAlly }, new ICharacterBase[] { enemy });

                Assert.IsTrue(pipeline.PassiveRuntime.IsGoldenShieldGlowActive(panYan), "前排磐岩·黄金应激活【金盾鎏辉】。");
                Assert.IsTrue(pipeline.StepRound(), "场景推进失败：" + roleLayer);

                BattleActionRecord panYanAction = allActions.FirstOrDefault(r => string.Equals(r.ActorId, PanYanUnitId, StringComparison.Ordinal));
                Assert.IsNotNull(panYanAction);
                Assert.IsTrue(panYanAction.IsUltimate, "持有【点数储备】应释放大招：" + roleLayer);

                // 下一位合格友军获得【点数储备】
                Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                    e.EventKind == CombatEventKind.BuffTriggered
                    && string.Equals(e.AttackerId, PanYanUnitId, StringComparison.Ordinal)
                    && string.Equals(e.TargetId, "T257_ALLY_NEXT", StringComparison.Ordinal)
                    && e.TriggerTags.Contains("点数储备")),
                    "下一位拥有【主攻被动】/【速攻被动】的存活友军应获得【点数储备】：" + roleLayer);
                Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                    e.EventKind == CombatEventKind.BuffTriggered
                    && string.Equals(e.TargetId, "T257_ALLY_LATER", StringComparison.Ordinal)
                    && e.TriggerTags.Contains("点数储备")
                    && string.Equals(e.AttackerId, PanYanUnitId, StringComparison.Ordinal)),
                    "更后顺位的友军不应越过槽位 2 获得【点数储备】：" + roleLayer);

                // 触发且仅触发 1 次【连携】
                List<BattleActionRecord> assistRecords = allActions
                    .Where(r => string.Equals(r.ActorId, "T257_ALLY_NEXT", StringComparison.Ordinal) && r.TriggerTags.Contains("连携"))
                    .ToList();
                Assert.AreEqual(1, assistRecords.Count, "应仅为下一位友军触发 1 次【连携】：" + roleLayer);
                Assert.IsFalse(allActions.Any(r =>
                    string.Equals(r.ActorId, "T257_ALLY_LATER", StringComparison.Ordinal) && r.TriggerTags.Contains("连携")),
                    "更后顺位友军不应触发【连携】：" + roleLayer);
                Assert.Greater(
                    allActions.IndexOf(assistRecords[0]),
                    allActions.IndexOf(panYanAction),
                    "【连携】追击应发生在大招结算后：" + roleLayer);

                // 无条件同时触发：自身获得【灵盾-50】（392 * 50% = 196）与【集中-全体】（护盾掉完后取消）
                Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                    e.EventKind == CombatEventKind.BuffTriggered
                    && string.Equals(e.TargetId, PanYanUnitId, StringComparison.Ordinal)
                    && e.TriggerTags.Contains("鎏金敕令")
                    && e.TriggerTags.Contains("灵盾-50")
                    && e.FinalAmount == 196),
                    "自身有盾时也应无条件获得【灵盾-50】(196)：" + roleLayer);
                Assert.AreEqual(274, panYan.CurrentShield, "【金盾鎏辉】78 + 【灵盾-50】196 = 274：" + roleLayer);
                Assert.AreEqual(FocusMode.All, panYan.FocusMode, "大招应无条件赋予自身【集中-全体】：" + roleLayer);
                Assert.IsTrue(panYan.ClearFocusWhenShieldDepleted, "磐岩·黄金的【集中-全体】应在破盾后自动取消：" + roleLayer);
            }
        }

        // ==================================================================
        // Part 5: 【鎏金敕令】c) 无盾：无条件自身【灵盾-50】+【集中-全体】，且仍授予友军
        // ==================================================================

        [Test]
        public void PanYanUltimate_WithoutShield_GrantsSelfSpiritShield50FocusAndStillGrantsAlly()
        {
            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 4); // 中排，未激活【金盾鎏辉】
            panYan.ApplyPointReserve();
            CharacterBase qualifyingAlly = CreateSimpleUnit(
                "T257_NOSHIELD_ALLY",
                RoleType.DPS,
                TeamSide.Player,
                slot: 5,
                hp: 500,
                atk: 30,
                def: 0,
                spd: 1,
                profile: CreateSimpleProfile("拥有【主攻被动】;"));
            CharacterBase enemy = CreateSimpleUnit("T257_NOSHIELD_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreateAutoUltimatePipeline();
            var allActions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += record =>
            {
                if (record != null)
                {
                    allActions.Add(record);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { panYan, qualifyingAlly }, new ICharacterBase[] { enemy });

            Assert.IsFalse(pipeline.PassiveRuntime.IsGoldenShieldGlowActive(panYan), "中排不应激活【金盾鎏辉】。");
            Assert.AreEqual(392, panYan.MaxHp, "开战【生命提升-100】应已将 MaxHp 提升至 392。");
            Assert.AreEqual(0, panYan.CurrentShield, "大招前不应存在护盾。");

            Assert.IsTrue(pipeline.StepRound());

            // Round(392 * 50%) = 196（AwayFromZero）
            Assert.AreEqual(196, panYan.CurrentShield, "自身应无条件获得按提升后 MaxHp(392) 50% 计算的【灵盾-50】= 196。");

            BattleCombatEvent shieldEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.TargetId, PanYanUnitId, StringComparison.Ordinal)
                && e.TriggerTags.Contains("鎏金敕令")
                && e.TriggerTags.Contains("灵盾-50"));
            Assert.IsNotNull(shieldEvent, "事件流应包含【鎏金敕令】施加【灵盾-50】的 BuffTriggered。");
            Assert.AreEqual(196, shieldEvent.FinalAmount);
            Assert.AreEqual(196, shieldEvent.ShieldAmount, "BuffTriggered 应携带最新 ShieldAmount。");
            Assert.AreEqual(196, shieldEvent.ShieldMax, "BuffTriggered 应携带最新 ShieldMax。");
            Assert.AreEqual(392, shieldEvent.MaxHp);
            Assert.AreEqual(1, shieldEvent.RoundIndex);
            Assert.IsFalse(shieldEvent.DetailText.Contains("\u25B6"));

            Assert.AreEqual(FocusMode.All, panYan.FocusMode, "无盾时也应无条件获得【集中-全体】。");
            Assert.IsTrue(panYan.ClearFocusWhenShieldDepleted, "磐岩·黄金的【集中-全体】应在破盾后自动取消。");

            // 无盾时仍无条件授予下一位合格友军【点数储备】并触发 1 次【连携】
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.AttackerId, PanYanUnitId, StringComparison.Ordinal)
                && string.Equals(e.TargetId, "T257_NOSHIELD_ALLY", StringComparison.Ordinal)
                && e.TriggerTags.Contains("点数储备")),
                "无盾时下一位合格友军仍应获得【点数储备】。");
            Assert.AreEqual(
                1,
                allActions.Count(r => string.Equals(r.ActorId, "T257_NOSHIELD_ALLY", StringComparison.Ordinal) && r.TriggerTags.Contains("连携")),
                "无盾时仍应为下一位合格友军触发 1 次【连携】。");

            // 开战自身【点数储备】会先于大招消耗并产生事件；【鎏金敕令】不应给自身施加【点数储备】
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.TargetId, PanYanUnitId, StringComparison.Ordinal)
                && e.TriggerTags.Contains("鎏金敕令")
                && e.TriggerTags.Contains("点数储备")),
                "【鎏金敕令】不应给自身误发【点数储备】。");
        }

        // ==================================================================
        // Part 6: 【鎏金敕令】d) 无合格友军：友军段静默跳过，自身增益照常生效
        // ==================================================================

        [Test]
        public void PanYanUltimate_WithShield_NoQualifyingAlly_SilentlySkipsWithoutException()
        {
            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 1); // 前排，有【金盾鎏辉】护盾
            panYan.ApplyPointReserve();
            CharacterBase nonQualifyingAlly = CreateSimpleUnit(
                "T257_ALLY_TANK",
                RoleType.Tank,
                TeamSide.Player,
                slot: 2,
                hp: 500,
                atk: 0,
                def: 0,
                spd: 1,
                profile: CreateSimpleProfile("拥有【坦克被动】;"));
            CharacterBase enemy = CreateSimpleUnit("T257_NOQUAL_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 50000, atk: 0, def: 0, spd: 0);

            BattlePipeline pipeline = CreateAutoUltimatePipeline();
            var allActions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += record =>
            {
                if (record != null)
                {
                    allActions.Add(record);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { panYan, nonQualifyingAlly }, new ICharacterBase[] { enemy });

            bool stepped = false;
            Assert.DoesNotThrow(() => { stepped = pipeline.StepRound(); }, "无符合条件的【主攻被动】/【速攻被动】友军时不得抛出异常。");
            Assert.IsTrue(stepped, "场景应正常推进一回合。");

            Assert.IsFalse(allActions.Any(r => r.TriggerTags.Contains("连携")), "无合格友军时不应触发【连携】。");
            Assert.IsFalse(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.TargetId, "T257_ALLY_TANK", StringComparison.Ordinal)
                && e.TriggerTags.Contains("点数储备")
                && string.Equals(e.AttackerId, PanYanUnitId, StringComparison.Ordinal)),
                "无合格友军时不应施加【点数储备】。");
            Assert.IsFalse(nonQualifyingAlly.HasPointReserve);

            // 友军段静默跳过，但自身【灵盾-50】与【集中-全体】仍无条件生效
            Assert.AreEqual(274, panYan.CurrentShield, "无合格友军时自身仍应获得【灵盾-50】：78 + 196 = 274。");
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.TargetId, PanYanUnitId, StringComparison.Ordinal)
                && e.TriggerTags.Contains("鎏金敕令")
                && e.TriggerTags.Contains("灵盾-50")),
                "无合格友军时自身仍应获得【灵盾-50】事件。");
            Assert.AreEqual(FocusMode.All, panYan.FocusMode);
            Assert.IsTrue(panYan.ClearFocusWhenShieldDepleted);
        }

        // ==================================================================
        // Part 7: 【鎏金敕令】护盾清空后自动取消【集中-全体】
        // ==================================================================

        [Test]
        public void PanYanUltimate_ShieldDepleted_ClearsFocusAllAutomatically()
        {
            CharacterBase panYan = CreatePanYan(TeamSide.Player, slot: 4); // 中排，无【金盾鎏辉】
            panYan.ApplyPointReserve();
            CharacterBase enemy = CreateSimpleUnit("T257_FOCUS_CLEAR_ENEMY", RoleType.Tank, TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreateAutoUltimatePipeline();
            pipeline.Initialize(new ICharacterBase[] { panYan }, new ICharacterBase[] { enemy });

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(196, panYan.CurrentShield);
            Assert.AreEqual(FocusMode.All, panYan.FocusMode, "大招后应持有【集中-全体】。");
            Assert.IsTrue(panYan.ClearFocusWhenShieldDepleted, "大招后应标记破盾自动取消【集中】。");

            // 仅部分消耗护盾：仍保留【集中-全体】
            Assert.AreEqual(50, panYan.AbsorbDamageWithShield(50));
            Assert.AreEqual(146, panYan.CurrentShield);
            Assert.AreEqual(FocusMode.All, panYan.FocusMode, "护盾未耗尽时不应取消【集中-全体】。");
            Assert.IsTrue(panYan.ClearFocusWhenShieldDepleted);

            // 护盾耗尽归零：立即取消【集中-全体】并清除标记
            Assert.AreEqual(146, panYan.AbsorbDamageWithShield(146));
            Assert.AreEqual(0, panYan.CurrentShield);
            Assert.AreEqual(FocusMode.None, panYan.FocusMode, "护盾耗尽后应自动取消【集中-全体】。");
            Assert.IsFalse(panYan.HasFocus);
            Assert.IsFalse(panYan.ClearFocusWhenShieldDepleted, "破盾取消后标记应复位。");
        }
    }
}
