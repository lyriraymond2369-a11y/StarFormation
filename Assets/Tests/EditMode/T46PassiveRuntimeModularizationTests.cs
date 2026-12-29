using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T46 CharacterPassiveRuntime 拆分 4 个 partial class 与 CombatEffectExecutor 复用回归测试：
    /// 1) KeywordHelpers.ApplySpiritShield 正常加盾、事件字段与边界一致性；
    /// 2) KeywordGranting 复用 CombatEffectExecutor 的结构化词条授予路径（护盾/治疗/点数/蓄力/连携储备/隐身等）；
    /// 3) StructuredEffects 磐岩·摩羯 TargetHasTankPassive 隐身条件对 Tank 与非 Tank 目标的分流一致性；
    /// 4) 主类九重齿轮主脑 P1 -> P2 -> P3 阶段查询与死亡复生阶段流转一致性。
    /// </summary>
    [TestFixture]
    public sealed class T46PassiveRuntimeModularizationTests
    {
        private static string CharactersDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        private sealed class FixedRandomSource : IRandomSource
        {
            private readonly int _value;

            public FixedRandomSource(int value = 0)
            {
                _value = value;
            }

            public int NextInclusive(int min, int max)
            {
                return Math.Max(min, Math.Min(max, _value));
            }
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            RoleType roleType,
            TeamSide side,
            int slotIndex,
            int maxHp = 200,
            int attack = 30,
            int defense = 10,
            int speed = 15,
            int maxUltimatePoints = 5,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: roleType,
                teamSide: side,
                slotIndex: slotIndex,
                randomSource: new FixedRandomSource(),
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static CharacterBase LoadCharacterFromDisk(string unitId, TeamSide teamSide, int slotIndex)
        {
            string path = Path.Combine(CharactersDirectory, unitId + ".json");
            Assert.IsTrue(File.Exists(path), "Missing character JSON: " + path);
            string json = File.ReadAllText(path);
            CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(json, unitId + ".json");
            CharacterDefinition def = dto.ToCharacterDefinition();
            CharacterProfile profile = def.ToCharacterProfile();

            return new CharacterBase(
                roleType: def.RoleType,
                teamSide: teamSide,
                slotIndex: slotIndex,
                randomSource: new FixedRandomSource(),
                instanceId: def.UnitId,
                maxHpOverride: def.MaxHp,
                attackOverride: def.Attack,
                defenseOverride: def.Defense,
                speedOverride: def.Speed,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        [Test]
        public void ApplySpiritShield_UsesCombatEffectExecutorAndEmitsConsistentEventAndBoundaries()
        {
            CharacterBase source = CreateUnit("src_1", RoleType.Balanced, TeamSide.Player, 1, maxHp: 200);
            CharacterBase target = CreateUnit("tgt_1", RoleType.Tank, TeamSide.Player, 2, maxHp: 250);
            var events = new List<BattleCombatEvent>();

            int gained = CharacterPassiveRuntime.ApplySpiritShield(
                source: source,
                target: target,
                percent: 20,
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                emitEvent: events.Add,
                sourcePassiveTag: "金盾鎏辉");

            Assert.AreEqual(50, gained);
            Assert.AreEqual(50, target.CurrentShield);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(CombatEventKind.BuffTriggered, events[0].EventKind);
            Assert.AreEqual(50, events[0].RawAmount);
            Assert.AreEqual(50, events[0].FinalAmount);
            Assert.AreEqual("金盾鎏辉 灵盾+50", events[0].DetailText);
            CollectionAssert.AreEqual(new[] { "金盾鎏辉", "灵盾-20" }, events[0].TriggerTags);

            // 边界：0 百分比与已阵亡目标不加盾不发事件
            Assert.AreEqual(0, CharacterPassiveRuntime.ApplySpiritShield(
                source, target, 0, 1, 2, TeamSide.Player, events.Add));
            target.TakeDamage(999);
            Assert.AreEqual(0, CharacterPassiveRuntime.ApplySpiritShield(
                source, target, 20, 1, 2, TeamSide.Player, events.Add));
            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void GrantStructuredKeyword_ReusedExecutorPaths_ApplyStateAndEmitExpectedEvents()
        {
            var ultimateEffects = new[]
            {
                new CharacterEffectEntryDto(
                    trigger: "OnUltimateResolved",
                    condition: null,
                    target: "Self",
                    effect: "GrantKeywords",
                    value: null,
                    element: ElementType.None,
                    keywords: new[]
                    {
                        "点数储备",
                        "连携储备",
                        "枷锁抵抗",
                        "点数获取-2",
                        "护盾-35",
                        "生命补给-25",
                        "生命恢复-10",
                        "暴击蓄力-30",
                        "战役激增-20",
                        "回合获取-1",
                        "死亡复生-50",
                        "隐身"
                    }),
                new CharacterEffectEntryDto(
                    trigger: "OnUltimateResolved",
                    condition: null,
                    target: "PrimaryTarget",
                    effect: "GrantKeywords",
                    value: null,
                    element: ElementType.None,
                    keywords: new[] { "点数降低-2" })
            };

            var profile = new CharacterProfile(
                displayName: "T46测试者",
                title: "重构验收",
                basicAttackName: "测试普攻",
                basicAttackDescription: "造成伤害",
                ultimateName: "测试大招",
                ultimateDescription: "触发多项结构化词条",
                ultimateEffects: ultimateEffects);

            CharacterBase actor = CreateUnit("actor_1", RoleType.Balanced, TeamSide.Player, 1, maxHp: 200, maxUltimatePoints: 6, profile: profile);
            actor.TakeDamage(80); // 120 / 200，便于验证生命补给与生命恢复
            CharacterBase target = CreateUnit("enemy_1", RoleType.DPS, TeamSide.Enemy, 1, maxHp: 200, maxUltimatePoints: 6);
            target.GainUltimatePoints(3);

            var runtime = new CharacterPassiveRuntime();
            var allies = new ICharacterBase[] { actor };
            var enemies = new ICharacterBase[] { target };
            var events = new List<BattleCombatEvent>();

            runtime.InitializeForBattle(allies, enemies, TeamSide.Player, events.Add);
            runtime.OnUltimateResolved(
                actor: actor,
                target: target,
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                playerUnits: allies,
                enemyUnits: enemies,
                emitEvent: events.Add);

            Assert.IsTrue(actor.HasPointReserve);
            Assert.AreEqual(1, actor.AssistReserveStacks);
            Assert.AreEqual(1, actor.ShackleResistStacks);
            Assert.AreEqual(2, actor.CurrentUltimatePoints);
            Assert.AreEqual(35, actor.CurrentShield);
            Assert.AreEqual(165, actor.CurrentHp); // 120 + 25 + 20
            Assert.AreEqual(0.30, actor.CritChargeBonusRate, 1e-9);
            Assert.AreEqual(0.20, actor.BattleSurgeBonusRate, 1e-9);
            Assert.AreEqual(1, actor.ExtraTurnStacks);
            Assert.AreEqual(1, actor.DeathReviveStacks);
            Assert.IsTrue(actor.IsStealthed);
            Assert.AreEqual(1, target.CurrentUltimatePoints); // 3 - 2

            Assert.IsTrue(events.Any(e => e.TargetId == actor.InstanceId && e.DetailText == "测试大招 护盾+35"));
            Assert.IsTrue(events.Any(e => e.TargetId == actor.InstanceId && e.DetailText == "测试大招 生命补给+25" && e.EventKind == CombatEventKind.Heal));
            Assert.IsTrue(events.Any(e => e.TargetId == actor.InstanceId && e.DetailText == "测试大招 生命恢复+20" && e.EventKind == CombatEventKind.Heal));
            Assert.IsTrue(events.Any(e => e.TargetId == actor.InstanceId && e.TriggerTags.Contains("隐身") && e.HasElementStateSnapshot && e.TargetIsStealthed));
            Assert.IsTrue(events.Any(e => e.TargetId == target.InstanceId && e.TriggerTags.Contains("点数降低-2") && e.FinalAmount == 2));
        }

        [Test]
        public void StructuredEffects_PanYanMoJie_TargetHasTankPassive_AppliesStealthOnlyToTankTarget()
        {
            CharacterBase moJie = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 2);
            CharacterBase tankEnemy = CreateUnit("enemy_tank", RoleType.Tank, TeamSide.Enemy, 1, maxHp: 300, maxUltimatePoints: 5);
            CharacterBase dpsEnemy = CreateUnit("enemy_dps", RoleType.DPS, TeamSide.Enemy, 2, maxHp: 300, maxUltimatePoints: 5);
            tankEnemy.GainUltimatePoints(3);
            dpsEnemy.GainUltimatePoints(3);

            var runtime = new CharacterPassiveRuntime();
            var allies = new ICharacterBase[] { moJie };
            var enemies = new ICharacterBase[] { tankEnemy, dpsEnemy };
            var events = new List<BattleCombatEvent>();

            runtime.InitializeForBattle(allies, enemies, TeamSide.Player, events.Add);

            // 对坦克目标：扣 2 点大招点数并施加隐身
            runtime.OnUltimateHit(
                actor: moJie,
                target: tankEnemy,
                isPierced: false,
                roundIndex: 1,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                playerUnits: allies,
                enemyUnits: enemies,
                emitEvent: events.Add);

            Assert.AreEqual(1, tankEnemy.CurrentUltimatePoints);
            Assert.IsTrue(tankEnemy.IsStealthed);

            // 对非坦克目标：扣 2 点大招点数但不施加隐身
            runtime.OnUltimateHit(
                actor: moJie,
                target: dpsEnemy,
                isPierced: false,
                roundIndex: 1,
                turnIndex: 2,
                firstMover: TeamSide.Player,
                playerUnits: allies,
                enemyUnits: enemies,
                emitEvent: events.Add);

            Assert.AreEqual(1, dpsEnemy.CurrentUltimatePoints);
            Assert.IsFalse(dpsEnemy.IsStealthed);
        }

        [Test]
        public void OvermindBoss_PhaseInitializationAndDeathReviveTransitions_StayConsistent()
        {
            CharacterBase boss = LoadCharacterFromDisk("BOSS_九重齿轮主脑", TeamSide.Enemy, 5);
            CharacterBase ally = CreateUnit("ally_1", RoleType.DPS, TeamSide.Player, 1, maxHp: 300);

            var runtime = new CharacterPassiveRuntime();
            var players = new ICharacterBase[] { ally };
            var enemies = new ICharacterBase[] { boss };
            var events = new List<BattleCombatEvent>();

            runtime.InitializeForBattle(players, enemies, TeamSide.Player, events.Add);

            Assert.IsTrue(CharacterPassiveRuntime.IsNineGearOvermindBoss(boss));
            Assert.IsTrue(CharacterPassiveRuntime.HasBossTrait(boss));
            Assert.AreEqual(1, runtime.GetOvermindBossPhase(boss));

            // 第一次死亡复生：P1 -> P2
            runtime.OnUnitDeathRevived(
                unit: boss,
                teamUnits: enemies,
                roundIndex: 2,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                emitEvent: events.Add);
            Assert.AreEqual(2, runtime.GetOvermindBossPhase(boss));

            // 第二次死亡复生：P2 -> P3
            runtime.OnUnitDeathRevived(
                unit: boss,
                teamUnits: enemies,
                roundIndex: 3,
                turnIndex: 1,
                firstMover: TeamSide.Player,
                emitEvent: events.Add);
            Assert.AreEqual(3, runtime.GetOvermindBossPhase(boss));
        }
    }
}
