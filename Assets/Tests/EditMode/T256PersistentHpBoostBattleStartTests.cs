using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T25.6 开战常驻数值被动【生命提升-X】结算验收测试：
    /// 1) 【磐岩·黄金】（星灵_磐岩黄金）开战初始化即结算【生命提升-100】：MaxHp/CurrentHp 196 -> 392（+100% = +196），
    ///    并发出携带最新 RemainingHp / MaxHp 的 BuffTriggered 事件；
    /// 2) 严格早于第 1 大回合【金盾鎏辉】的【灵盾-20】结算，护盾按提升后的 392 计算：Round(392 * 20%) = 78；
    /// 3) 通用【生命提升-X】对任意配置了 PassivePersistentLayer 的存活单位生效（含受伤状态同步抬升、多词条叠加、阵亡不复活）；
    /// 4) 仅出现在触发层（PassiveTriggerLayer）的【生命提升-X】不会在开战初始化误触发；无【生命提升-X】的角色不受影响。
    /// </summary>
    [TestFixture]
    public sealed class T256PersistentHpBoostBattleStartTests
    {
        private static CharacterBase CreateUnitFromDefinition(
            CharacterDefinition def,
            TeamSide side = TeamSide.Player,
            int slot = 1)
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
                critRate: def.CritRate,
                critResist: def.CritResist,
                blockRate: def.BlockRate,
                pierceRate: def.PierceRate,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        private static CharacterBase CreateSimpleUnit(
            string id,
            TeamSide side,
            int slot,
            int hp,
            int atk = 10,
            int def = 5,
            int spd = 10,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: RoleType.Tank,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile);
        }

        [Test]
        public void PanYanHuangJin_BattleInitialize_AppliesHpBoost100PercentAndEmitsEventBeforeRound1SpiritShield()
        {
            Assert.IsTrue(
                CharacterTemplateCatalog.Default.TryGetDefinition("星灵_磐岩黄金", out CharacterDefinition panYanDef),
                "默认目录应包含 星灵_磐岩黄金。");
            Assert.AreEqual(196, panYanDef.MaxHp);

            CharacterBase panYan = CreateUnitFromDefinition(panYanDef, TeamSide.Player, slot: 1);
            CharacterBase dummyEnemy = CreateSimpleUnit("enemy_dummy", TeamSide.Enemy, slot: 1, hp: 500, atk: 1, def: 100, spd: 1);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                new RowPriorityTargetSelector(GameConfig.Default),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(256));

            pipeline.Initialize(new ICharacterBase[] { panYan }, new ICharacterBase[] { dummyEnemy });

            // 1) 初始化阶段已结算【生命提升-100】（百分比 +100%：196 -> 392）
            Assert.AreEqual(392, panYan.MaxHp, "【生命提升-100】应按 +100% 将 MaxHp 从 196 提升至 392。");
            Assert.AreEqual(392, panYan.CurrentHp, "满血开战时 CurrentHp 应同步提升至 392。");
            Assert.AreEqual(0, panYan.CurrentShield, "初始化阶段尚未进入第 1 大回合，不应提前触发【灵盾-20】。");
            Assert.IsTrue(pipeline.PassiveRuntime.IsGoldenShieldGlowActive(panYan));

            Assert.AreEqual(1, pipeline.CombatEvents.Count, "开战初始化应记录 1 条【生命提升-100】事件供 UI 同步血量上限。");
            BattleCombatEvent hpBoostEvent = pipeline.CombatEvents[0];
            Assert.AreEqual(0, hpBoostEvent.RoundIndex);
            Assert.AreEqual(CombatEventKind.BuffTriggered, hpBoostEvent.EventKind);
            Assert.AreEqual("星灵_磐岩黄金", hpBoostEvent.TargetId);
            Assert.AreEqual(196, hpBoostEvent.FinalAmount);
            Assert.AreEqual(392, hpBoostEvent.RemainingHp);
            Assert.AreEqual(392, hpBoostEvent.MaxHp);
            CollectionAssert.Contains(hpBoostEvent.TriggerTags.ToArray(), "生命提升-100");
            Assert.IsFalse(hpBoostEvent.DetailText.Contains("\u25B6"));

            // 2) 进入第 1 大回合：【金盾鎏辉】施加【灵盾-20】，按提升后的 392 计算：Round(392 * 20%) = 78
            Assert.IsTrue(pipeline.StepRound());

            BattleCombatEvent shieldEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && e.TargetId == "星灵_磐岩黄金"
                && e.TriggerTags.Contains("灵盾-20"));

            Assert.IsNotNull(shieldEvent, "第 1 大回合应触发【金盾鎏辉】并施加【灵盾-20】。");
            Assert.AreEqual(1, shieldEvent.RoundIndex);
            Assert.AreEqual(78, shieldEvent.FinalAmount, "【灵盾-20】应按提升后 MaxHp(392) 的 20% 计算得 78。");
            Assert.AreEqual(78, shieldEvent.ShieldAmount);
            Assert.AreEqual(392, shieldEvent.MaxHp);

            int hpBoostIndex = pipeline.CombatEvents.ToList().IndexOf(hpBoostEvent);
            int shieldIndex = pipeline.CombatEvents.ToList().IndexOf(shieldEvent);
            Assert.Less(hpBoostIndex, shieldIndex, "【生命提升-100】事件必须严格早于【灵盾-20】事件。");
        }

        [Test]
        public void GenericPersistentHpBoost_DamagedAndStackingUnits_SyncMaxHpAndCurrentHp()
        {
            var singleProfile = new CharacterProfile(
                displayName: "测试卫士A",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "攻击。",
                ultimateName: "大招",
                ultimateDescription: "大招。",
                passivePersistentLayer: "拥有【生命提升-25】;");

            var stackedProfile = new CharacterProfile(
                displayName: "测试卫士B",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "攻击。",
                ultimateName: "大招",
                ultimateDescription: "大招。",
                passivePersistentLayer: "拥有【生命提升-20】、【生命提升-30】;");

            CharacterBase damagedUnit = CreateSimpleUnit("custom_hp_a", TeamSide.Player, slot: 1, hp: 200, profile: singleProfile);
            damagedUnit.TakeDamage(50); // 150 / 200
            CharacterBase stackedUnit = CreateSimpleUnit("custom_hp_b", TeamSide.Player, slot: 2, hp: 200, profile: stackedProfile);
            CharacterBase enemy = CreateSimpleUnit("enemy_1", TeamSide.Enemy, slot: 1, hp: 200);

            var pipeline = new BattlePipeline();
            pipeline.Initialize(new ICharacterBase[] { damagedUnit, stackedUnit }, new ICharacterBase[] { enemy });

            Assert.AreEqual(250, damagedUnit.MaxHp);
            Assert.AreEqual(200, damagedUnit.CurrentHp);
            Assert.AreEqual(300, stackedUnit.MaxHp);
            Assert.AreEqual(300, stackedUnit.CurrentHp);

            Assert.AreEqual(2, pipeline.CombatEvents.Count);
            Assert.AreEqual("custom_hp_a", pipeline.CombatEvents[0].TargetId);
            Assert.AreEqual(200, pipeline.CombatEvents[0].RemainingHp);
            Assert.AreEqual(250, pipeline.CombatEvents[0].MaxHp);
            Assert.AreEqual("custom_hp_b", pipeline.CombatEvents[1].TargetId);
            Assert.AreEqual(300, pipeline.CombatEvents[1].RemainingHp);
            Assert.AreEqual(300, pipeline.CombatEvents[1].MaxHp);
        }

        [Test]
        public void TriggerLayerOnlyAndNonHpBoostUnits_DoNotBoostAtInitialize()
        {
            var triggerOnlyProfile = new CharacterProfile(
                displayName: "触发层测试",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "攻击。",
                ultimateName: "大招",
                ultimateDescription: "大招。",
                passivePersistentLayer: "拥有【受伤降低-20】;",
                passiveTriggerLayer: "回合开始时获得【生命提升-50】;");

            CharacterBase triggerOnlyUnit = CreateSimpleUnit("trigger_only", TeamSide.Player, slot: 1, hp: 200, profile: triggerOnlyProfile);
            CharacterBase deadUnit = CreateSimpleUnit(
                "dead_boost",
                TeamSide.Player,
                slot: 2,
                hp: 200,
                profile: new CharacterProfile(
                    displayName: "阵亡测试",
                    title: "测试",
                    basicAttackName: "普攻",
                    basicAttackDescription: "攻击。",
                    ultimateName: "大招",
                    ultimateDescription: "大招。",
                    passivePersistentLayer: "拥有【生命提升-100】;"));
            deadUnit.TakeDamage(200);

            CharacterBase enemy = CreateSimpleUnit("enemy_plain", TeamSide.Enemy, slot: 1, hp: 200);

            var pipeline = new BattlePipeline();
            pipeline.Initialize(new ICharacterBase[] { triggerOnlyUnit, deadUnit }, new ICharacterBase[] { enemy });

            Assert.AreEqual(200, triggerOnlyUnit.MaxHp);
            Assert.AreEqual(200, triggerOnlyUnit.CurrentHp);
            Assert.IsFalse(deadUnit.IsAlive);
            Assert.AreEqual(200, deadUnit.MaxHp);
            Assert.AreEqual(0, deadUnit.CurrentHp);
            // T25.9 起长期层【受伤降低-20】会在开战初始化结算 1 次 BuffTriggered 事件；触发层【生命提升-50】仍不参与开战结算
            Assert.AreEqual(1, pipeline.CombatEvents.Count,
                "仅长期层【受伤降低-20】应在开战结算 1 次；触发层【生命提升-50】不得在开战初始化结算。");
            BattleCombatEvent damageTakenDownEvent = pipeline.CombatEvents[0];
            Assert.AreEqual(CombatEventKind.BuffTriggered, damageTakenDownEvent.EventKind);
            Assert.AreEqual("trigger_only", damageTakenDownEvent.TargetId);
            Assert.AreEqual(20, damageTakenDownEvent.FinalAmount);
            Assert.AreEqual(0.20, triggerOnlyUnit.DamageTakenDownRate, 1e-12);
            Assert.AreEqual(0.0, deadUnit.DamageTakenDownRate, 1e-12, "阵亡单位不应获得开战常驻被动。");
        }
    }
}
