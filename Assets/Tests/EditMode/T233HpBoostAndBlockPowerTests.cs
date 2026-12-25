using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T23.3 新增【生命提升-X】与【格挡之力-X】EditMode 验收测试：
    /// 1) KeywordCatalog 总数 53 与两项词条元数据 / EffectDefinition ID 常量；
    /// 2) KeywordTextParser 解析 【生命提升-20】 与 【格挡之力-30】，CharacterKeywordAuditor 归类为 RegisteredImplemented；
    /// 3) ApplyHpBoostPercent：同步提升 MaxHp 与 CurrentHp（100/200 -> 140/240）、四舍五入、阵亡不复活、0/负数边界安全；
    /// 4) 格挡之力：临时提升有效格挡率并钳制上限 1.0、受击结算后（无论是否触发格挡）立即解除、下次受击恢复原格挡率、
    ///    阵亡清空、非法参数校验。
    /// </summary>
    [TestFixture]
    public sealed class T233HpBoostAndBlockPowerTests
    {
        private sealed class CountingRandomSource : IRandomSource
        {
            private readonly Queue<int> _values;
            public int CallCount { get; private set; }

            public CountingRandomSource(params int[] values)
            {
                _values = new Queue<int>(values);
            }

            public int NextInclusive(int min, int max)
            {
                CallCount++;
                if (_values.Count == 0)
                {
                    return min;
                }

                int next = _values.Dequeue();
                if (next < min) return min;
                if (next > max) return max;
                return next;
            }
        }

        private static CharacterBase CreateUnit(
            string id,
            RoleType role = RoleType.Balanced,
            TeamSide side = TeamSide.Player,
            int slot = 1,
            int hp = 200,
            int atk = 100,
            int def = 0,
            int spd = 10,
            double critRate = 0.0,
            double critResist = 0.0,
            double blockRate = 0.0,
            double pierceRate = 0.0)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: null,
                critRate: critRate,
                critResist: critResist,
                blockRate: blockRate,
                pierceRate: pierceRate);
        }

        // ==================================================================
        // Part 1: 词条目录、解析器与审计器
        // ==================================================================

        [Test]
        public void KeywordCatalog_RegistersT233Keywords_Total53AndEffectIdConstants()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();

            Assert.AreEqual(53, catalog.Count);
            Assert.AreEqual(53, catalog.All.Count);
            Assert.AreEqual(53, KeywordCatalog.Default.Count);

            Assert.IsTrue(catalog.TryGetById("kw_hp_boost", out KeywordDefinition hpBoost));
            Assert.AreEqual("kw_hp_boost", KeywordEffectIds.HpBoost);
            Assert.AreEqual("生命提升", hpBoost.DisplayName);
            Assert.AreEqual(KeywordCategory.Support, hpBoost.Category);
            Assert.IsTrue(hpBoost.IsStackable);
            Assert.IsFalse(hpBoost.IsCharacterExclusive);
            StringAssert.Contains("20%", hpBoost.FormatDescription(20));

            Assert.IsTrue(catalog.TryGetById("kw_block_power", out KeywordDefinition blockPower));
            Assert.AreEqual("kw_block_power", KeywordEffectIds.BlockPower);
            Assert.AreEqual("格挡之力", blockPower.DisplayName);
            Assert.AreEqual(KeywordCategory.Defense, blockPower.Category);
            Assert.IsTrue(blockPower.IsStackable);
            Assert.IsFalse(blockPower.IsCharacterExclusive);
            StringAssert.Contains("30%", blockPower.FormatDescription(30));
            StringAssert.Contains("受击后解除", blockPower.FormatDescription(30));

            Assert.IsFalse(hpBoost.ShortDescription.Contains("\u25B6"));
            Assert.IsFalse(blockPower.ShortDescription.Contains("\u25B6"));
        }

        [Test]
        public void KeywordTextParser_ParsesHpBoost20AndBlockPower30Tokens()
        {
            var parser = new KeywordTextParser(KeywordCatalog.CreateDefault());

            KeywordParseResult result = parser.Parse("获得【生命提升-20】并附带【格挡之力-30】。");

            KeywordTextToken[] keywordTokens = result.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(2, keywordTokens.Length);
            CollectionAssert.AreEqual(
                new[] { "kw_hp_boost", "kw_block_power" },
                result.Keywords.Select(k => k.Id).ToArray());

            Assert.AreEqual("【生命提升-20】", keywordTokens[0].Text);
            Assert.AreEqual("kw_hp_boost", keywordTokens[0].Keyword.Id);
            Assert.AreEqual(20, keywordTokens[0].NumericValue);
            Assert.AreEqual("20", keywordTokens[0].RawValueSuffix);
            StringAssert.Contains("20%", keywordTokens[0].FormattedDescription);

            Assert.AreEqual("【格挡之力-30】", keywordTokens[1].Text);
            Assert.AreEqual("kw_block_power", keywordTokens[1].Keyword.Id);
            Assert.AreEqual(30, keywordTokens[1].NumericValue);
            Assert.AreEqual("30", keywordTokens[1].RawValueSuffix);
            StringAssert.Contains("30%", keywordTokens[1].FormattedDescription);
        }

        [TestCase("【生命提升-20】", "kw_hp_boost", "生命提升")]
        [TestCase("【格挡之力-30】", "kw_block_power", "格挡之力")]
        public void CharacterKeywordAuditor_ClassifiesT233TokensAsRegisteredImplemented(
            string tokenText,
            string expectedKeywordId,
            string expectedDisplayName)
        {
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditText(
                $"测试效果{tokenText}。",
                fieldName: "被动-触发层");

            Assert.AreEqual(1, report.Findings.Count);
            Assert.AreEqual(0, report.UnknownCount);
            Assert.AreEqual(0, report.TextOnlyCount);
            Assert.AreEqual(0, report.CustomCount);
            Assert.AreEqual(1, report.ImplementedCount);
            Assert.IsFalse(report.HasErrors);
            CollectionAssert.IsEmpty(report.BareKeywordWarnings);
            CollectionAssert.IsEmpty(report.ForbiddenSymbolWarnings);

            KeywordAuditFinding finding = report.Findings[0];
            Assert.AreEqual(KeywordAuditStatus.RegisteredImplemented, finding.Status);
            Assert.AreEqual(tokenText, finding.RawToken);
            Assert.AreEqual(expectedKeywordId, finding.KeywordId);
            Assert.IsTrue(finding.Message.Contains(expectedDisplayName) || finding.Message.Contains("已接入"));
            CollectionAssert.IsEmpty(finding.Suggestions);
        }

        // ==================================================================
        // Part 2:【生命提升-X】
        // ==================================================================

        [Test]
        public void ApplyHpBoostPercent_20OnDamagedUnit_RaisesMaxHpAndCurrentHpSynchronously()
        {
            CharacterBase unit = CreateUnit("hp_boost_damaged", hp: 200);
            Assert.AreEqual(200, unit.MaxHp);
            Assert.AreEqual(200, unit.CurrentHp);

            Assert.AreEqual(100, unit.TakeDamage(100));
            Assert.AreEqual(200, unit.MaxHp);
            Assert.AreEqual(100, unit.CurrentHp);

            var hpEvents = new List<(int PreviousHp, int CurrentHp)>();
            unit.HpChanged += (sender, previous, current) => hpEvents.Add((previous, current));

            int applied = unit.ApplyHpBoostPercent(20);

            Assert.AreEqual(40, applied);
            Assert.AreEqual(240, unit.MaxHp);
            Assert.AreEqual(140, unit.CurrentHp);
            Assert.IsTrue(unit.IsAlive);
            Assert.AreEqual(1, hpEvents.Count, "应仅触发一次 HP 变更事件。");
            Assert.AreEqual((100, 140), hpEvents[0]);
        }

        [Test]
        public void ApplyHpBoostPercent_20OnFullHealthUnit_RaisesBothTo240()
        {
            CharacterBase unit = CreateUnit("hp_boost_full", hp: 200);

            Assert.AreEqual(40, unit.ApplyHpBoostPercent(20));
            Assert.AreEqual(240, unit.MaxHp);
            Assert.AreEqual(240, unit.CurrentHp);
        }

        [Test]
        public void ApplyHpBoostPercent_RoundsDeltaAwayFromZero_AndClampsCurrentHpToNewMax()
        {
            CharacterBase unit = CreateUnit("hp_boost_rounding", hp: 105);

            // 105 * 10% = 10.5 -> AwayFromZero = 11
            Assert.AreEqual(11, unit.ApplyHpBoostPercent(10));
            Assert.AreEqual(116, unit.MaxHp);
            Assert.AreEqual(116, unit.CurrentHp);

            // 200 * 20% = 40，输出不超出新 MaxHp
            CharacterBase second = CreateUnit("hp_boost_rounding_2", hp: 200);
            second.TakeDamage(150);
            Assert.AreEqual(40, second.ApplyHpBoostPercent(20));
            Assert.AreEqual(240, second.MaxHp);
            Assert.AreEqual(90, second.CurrentHp);
            Assert.LessOrEqual(second.CurrentHp, second.MaxHp);

            // 100 * 1% = 1 正常；40 * 1% = 0.4 -> 0 安全无副作用
            CharacterBase tiny = CreateUnit("hp_boost_tiny", hp: 40);
            var events = new List<(int PreviousHp, int CurrentHp)>();
            tiny.HpChanged += (sender, previous, current) => events.Add((previous, current));
            Assert.AreEqual(0, tiny.ApplyHpBoostPercent(1));
            Assert.AreEqual(40, tiny.MaxHp);
            Assert.AreEqual(40, tiny.CurrentHp);
            Assert.AreEqual(0, events.Count);
        }

        [Test]
        public void ApplyHpBoostPercent_DeadUnit_DoesNotReviveAndReturnsZero()
        {
            CharacterBase unit = CreateUnit("hp_boost_dead", hp: 100);
            Assert.AreEqual(100, unit.TakeDamage(100));
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0, unit.CurrentHp);

            int raisedEvents = 0;
            unit.HpChanged += (sender, previous, current) => raisedEvents++;
            int revivedEvents = 0;
            unit.Revived += (sender, hp) => revivedEvents++;

            Assert.AreEqual(0, unit.ApplyHpBoostPercent(20));
            Assert.AreEqual(100, unit.MaxHp);
            Assert.AreEqual(0, unit.CurrentHp);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0, raisedEvents);
            Assert.AreEqual(0, revivedEvents);
        }

        [Test]
        public void ApplyHpBoostPercent_ZeroAndNegativePercent_AreNoOp()
        {
            CharacterBase unit = CreateUnit("hp_boost_boundary", hp: 200);
            unit.TakeDamage(50);

            var events = new List<(int PreviousHp, int CurrentHp)>();
            unit.HpChanged += (sender, previous, current) => events.Add((previous, current));

            Assert.AreEqual(0, unit.ApplyHpBoostPercent(0));
            Assert.AreEqual(0, unit.ApplyHpBoostPercent(-1));
            Assert.AreEqual(0, unit.ApplyHpBoostPercent(-20));
            Assert.AreEqual(0, unit.ApplyHpBoostPercent(int.MinValue));
            Assert.AreEqual(200, unit.MaxHp);
            Assert.AreEqual(150, unit.CurrentHp);
            Assert.AreEqual(0, events.Count);
        }

        // ==================================================================
        // Part 3:【格挡之力-X】数据层与有效格挡率
        // ==================================================================

        [Test]
        public void ApplyBlockPower_RaisesEffectiveBlockRate_AndConsumeResetsIt()
        {
            CharacterBase unit = CreateUnit("bp_direct", blockRate: 0.25);
            Assert.AreEqual(0.25, unit.EffectiveBlockRate, 1e-12);
            Assert.AreEqual(0.0, unit.BlockPowerBonusRate, 1e-12);

            unit.ApplyBlockPower(0.30);

            Assert.AreEqual(0.30, unit.BlockPowerBonusRate, 1e-12);
            Assert.AreEqual(0.55, unit.EffectiveBlockRate, 1e-12);

            Assert.IsTrue(unit.ConsumeBlockPowerOnHit());
            Assert.AreEqual(0.0, unit.BlockPowerBonusRate, 1e-12);
            Assert.AreEqual(0.25, unit.EffectiveBlockRate, 1e-12);
            Assert.IsFalse(unit.ConsumeBlockPowerOnHit(), "已无临时加成时再次解除应安全返回 false。");
        }

        [Test]
        public void EffectiveBlockRate_ClampsToUpperBoundOne()
        {
            CharacterBase unit = CreateUnit("bp_clamp", blockRate: 0.80);

            unit.ApplyBlockPower(0.50);

            Assert.AreEqual(1.0, unit.EffectiveBlockRate, 1e-12);
            Assert.IsTrue(unit.BlockPowerBonusRate > 0.0);
            Assert.IsTrue(unit.BlockPowerBonusRate <= 1.0);

            unit.ApplyBlockPower(0.90);
            Assert.AreEqual(1.0, unit.EffectiveBlockRate, 1e-12);
            Assert.LessOrEqual(unit.BlockPowerBonusRate, 1.0);

            // 解析器给出的 30% 作为小数 0.30 施加时同样遵守上限 1.0
            CharacterBase saturated = CreateUnit("bp_clamp_30", blockRate: 0.90);
            saturated.ApplyBlockPower(30 / 100.0);
            Assert.AreEqual(1.0, saturated.EffectiveBlockRate, 1e-12);
            Assert.AreEqual(0.30, saturated.BlockPowerBonusRate, 1e-12);
        }

        [Test]
        public void ApplyBlockPower_ZeroNegativeIgnored_InvalidValuesThrow_AndDeathClears()
        {
            CharacterBase unit = CreateUnit("bp_validation", hp: 100, blockRate: 0.25);

            unit.ApplyBlockPower(0.0);
            unit.ApplyBlockPower(-0.30);
            Assert.AreEqual(0.0, unit.BlockPowerBonusRate, 1e-12);
            Assert.AreEqual(0.25, unit.EffectiveBlockRate, 1e-12);

            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyBlockPower(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyBlockPower(double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => unit.ApplyBlockPower(double.NegativeInfinity));

            unit.ApplyBlockPower(0.30);
            Assert.AreEqual(0.55, unit.EffectiveBlockRate, 1e-12);
            Assert.AreEqual(100, unit.TakeDamage(100));
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0.0, unit.BlockPowerBonusRate, 1e-12);

            unit.ApplyBlockPower(0.50);
            Assert.AreEqual(0.0, unit.BlockPowerBonusRate, 1e-12);
            Assert.AreEqual(0.25, unit.EffectiveBlockRate, 1e-12);
        }

        [Test]
        public void EffectResolver_BlockPowerAffectsBlockRoll_AndClampsAtOne()
        {
            var resolver = new EffectResolver();
            CharacterBase attacker = CreateUnit("bp_res_atk", role: RoleType.DPS, side: TeamSide.Player, slot: 1, atk: 100, spd: 20);
            CharacterBase defender = CreateUnit("bp_res_def", role: RoleType.Tank, side: TeamSide.Enemy, slot: 1, hp: 5000, spd: 10, blockRate: 0.25);
            defender.ApplyBlockPower(0.30); // 有效格挡率 0.55（阈值 5500）

            var rngBlocked = new CountingRandomSource(5499);
            DamageResolutionResult blocked = resolver.ResolveCombatDamage(attacker, defender, 100, rngBlocked);
            Assert.IsTrue(blocked.IsBlocked);
            Assert.AreEqual(50, blocked.FinalDamage);
            CollectionAssert.Contains(blocked.AppliedTags, "格挡");
            Assert.AreEqual(1, rngBlocked.CallCount);

            var rngNotBlocked = new CountingRandomSource(5500);
            DamageResolutionResult normal = resolver.ResolveCombatDamage(attacker, defender, 100, rngNotBlocked);
            Assert.IsFalse(normal.IsBlocked);
            Assert.AreEqual(100, normal.FinalDamage);
            Assert.AreEqual(1, rngNotBlocked.CallCount);

            // 钳制上限 1.0：即使随机数为最大值也必定格挡
            CharacterBase saturated = CreateUnit("bp_res_sat", role: RoleType.Tank, side: TeamSide.Enemy, slot: 1, hp: 5000, blockRate: 0.80);
            saturated.ApplyBlockPower(0.50);
            var rngMax = new CountingRandomSource(9999);
            DamageResolutionResult alwaysBlocked = resolver.ResolveCombatDamage(attacker, saturated, 100, rngMax);
            Assert.IsTrue(alwaysBlocked.IsBlocked);
            Assert.AreEqual(50, alwaysBlocked.FinalDamage);
            Assert.AreEqual(0, rngMax.CallCount, "有效格挡率达到 1.0 时无需消耗随机源。");
        }

        // ==================================================================
        // Part 4: BattlePipeline 全链路（受击后解除）
        // ==================================================================

        [Test]
        public void BattlePipeline_BufferedBlockPower_TriggersBlockThenConsumesOnHit()
        {
            CharacterBase attacker = CreateUnit("bp_pipe_atk", role: RoleType.DPS, side: TeamSide.Player, slot: 1, hp: 500, atk: 100, spd: 20);
            CharacterBase defender = CreateUnit("bp_pipe_def", role: RoleType.Tank, side: TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, spd: 10, blockRate: 0.25);

            defender.ApplyBlockPower(0.30); // 有效格挡率 0.55（阈值 5500）
            var rng = new CountingRandomSource(5499, 5499);
            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, rng, null, enableAutoUltimate: false);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { defender });

            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord first = pipeline.ActionLog.First(r => r.ActorId == "bp_pipe_atk");
            Assert.IsTrue(first.IsBlocked, "【格挡之力-30】应将格挡率由 25% 提升至 55%，随机数 5499 应触发格挡。");
            Assert.AreEqual(50, first.ActualDamage);
            CollectionAssert.Contains(first.TriggerTags, "格挡");
            CollectionAssert.Contains(first.TriggerTags, "格挡之力");
            Assert.AreEqual(0.0, defender.BlockPowerBonusRate, 1e-12, "受击结算完成后应立即解除【格挡之力】。");
            Assert.AreEqual(0.25, defender.EffectiveBlockRate, 1e-12);

            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord second = pipeline.ActionLog.Where(r => r.ActorId == "bp_pipe_atk").ToArray()[1];
            Assert.IsFalse(second.IsBlocked, "第 2 次受击应恢复原 25% 格挡率，随机数 5499 不再触发格挡。");
            Assert.AreEqual(100, second.ActualDamage);
            CollectionAssert.DoesNotContain(second.TriggerTags, "格挡之力");
            Assert.AreEqual(0.0, defender.BlockPowerBonusRate, 1e-12);
        }

        [Test]
        public void BattlePipeline_BlockPowerConsumedEvenWhenBlockDoesNotTrigger()
        {
            CharacterBase attacker = CreateUnit("bp_pipe2_atk", role: RoleType.DPS, side: TeamSide.Player, slot: 1, hp: 500, atk: 100, spd: 20);
            CharacterBase defender = CreateUnit("bp_pipe2_def", role: RoleType.Tank, side: TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, spd: 10, blockRate: 0.25);

            defender.ApplyBlockPower(0.30); // 有效格挡率 0.55（阈值 5500）
            var rng = new CountingRandomSource(6000, 3000);
            var pipeline = new BattlePipeline(
                GameConfig.Default, null, null, null, null, rng, null, enableAutoUltimate: false);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { defender });

            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord first = pipeline.ActionLog.First(r => r.ActorId == "bp_pipe2_atk");
            Assert.IsFalse(first.IsBlocked, "随机数 6000 超过 55% 阈值，不应触发格挡。");
            Assert.AreEqual(100, first.ActualDamage);
            CollectionAssert.DoesNotContain(first.TriggerTags, "格挡之力");
            Assert.AreEqual(0.0, defender.BlockPowerBonusRate, 1e-12, "未触发格挡也应立即解除【格挡之力】。");

            // 第 2 次随机数 3000：若未解除（55% 会格挡）则失败；已解除（25% 不格挡）才通过
            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord second = pipeline.ActionLog.Where(r => r.ActorId == "bp_pipe2_atk").ToArray()[1];
            Assert.IsFalse(second.IsBlocked, "第 2 次受击应使用恢复后的 25% 基础格挡率。");
            Assert.AreEqual(100, second.ActualDamage);
            Assert.AreEqual(0.0, defender.BlockPowerBonusRate, 1e-12);
        }
    }
}
