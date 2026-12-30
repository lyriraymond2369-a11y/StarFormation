using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T23 新增 10 项核心战斗词条（连携 / 连携储备 / 连击 / 群攻 / 集中 / 点数储备 / 灵力枷锁 / 枷锁抵抗 / 固伤提升 / 固伤降低）
    /// EditMode 验收测试：
    /// 1) KeywordCatalog 总数 53 与 10 项词条元数据、EffectDefinition 26 项与固伤加减通道；
    /// 2) KeywordTextParser 解析 【集中-全体/横向/纵向】 与整数参数令牌，并拒绝非法参数；
    /// 3) CharacterBase 状态模型（连携储备、集中、点数储备、灵力枷锁、枷锁抵抗、阵亡清理、上限与校验）；
    /// 4) 【固伤提升】/【固伤降低】在乘区之后精确加减并最低钳制为 0；
    /// 5) BattlePipeline 全链路：连击、群攻（无放回随机 + 溢出改打最前方）、连携储备触发连携且不死循环、
    ///    集中三模式伤害转移与同阵营覆盖、点数储备充满大招、灵力枷锁跳过出手且不充当冰底、枷锁抵抗免疫。
    /// </summary>
    [TestFixture]
    public sealed class T23NewKeywordsTests
    {
        private static readonly (string Id, string DisplayName, KeywordCategory Category, bool Stackable)[] ExpectedT23Keywords =
        {
            ("kw_assist_attack", "连携", KeywordCategory.Attack, false),
            ("kw_assist_reserve", "连携储备", KeywordCategory.Attack, true),
            ("kw_multi_hit", "连击", KeywordCategory.Attack, true),
            ("kw_aoe_extra", "群攻", KeywordCategory.Attack, true),
            ("kw_focus_redirect", "集中", KeywordCategory.Defense, false),
            ("kw_point_reserve", "点数储备", KeywordCategory.Support, false),
            ("kw_spirit_shackle", "灵力枷锁", KeywordCategory.Control, false),
            ("kw_shackle_resist", "枷锁抵抗", KeywordCategory.Defense, true),
            ("kw_flat_dmg_up", "固伤提升", KeywordCategory.Attack, true),
            ("kw_flat_dmg_down", "固伤降低", KeywordCategory.Defense, true)
        };

        // ==================================================================
        // Part 1: 词条目录与效果定义
        // ==================================================================

        [Test]
        public void KeywordCatalog_RegistersTenT23Keywords_Total53AndEffectDefinitions26()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            Assert.AreEqual(70, catalog.Count);
            Assert.AreEqual(70, KeywordCatalog.Default.Count);

            foreach ((string id, string displayName, KeywordCategory category, bool stackable) in ExpectedT23Keywords)
            {
                Assert.IsTrue(catalog.TryGetById(id, out KeywordDefinition def), "缺少 T23 词条：" + id);
                Assert.AreEqual(displayName, def.DisplayName, "显示名不正确：" + id);
                Assert.AreEqual(category, def.Category, "分类不正确：" + id);
                Assert.AreEqual(stackable, def.IsStackable, "叠层标记不正确：" + id);
                Assert.IsFalse(def.IsCharacterExclusive, "T23 词条应为通用效果：" + id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.ShortDescription), "描述不得为空：" + id);
                Assert.IsTrue(catalog.TryGetByDisplayName(displayName, out KeywordDefinition byName), "显示名不可反查：" + id);
                Assert.AreSame(def, byName);
            }

            Assert.AreEqual("kw_assist_attack", KeywordEffectIds.AssistAttack);
            Assert.AreEqual("kw_assist_reserve", KeywordEffectIds.AssistReserve);
            Assert.AreEqual("kw_multi_hit", KeywordEffectIds.MultiHit);
            Assert.AreEqual("kw_aoe_extra", KeywordEffectIds.AoeExtra);
            Assert.AreEqual("kw_focus_redirect", KeywordEffectIds.FocusRedirect);
            Assert.AreEqual("kw_point_reserve", KeywordEffectIds.PointReserve);
            Assert.AreEqual("kw_spirit_shackle", KeywordEffectIds.SpiritShackle);
            Assert.AreEqual("kw_shackle_resist", KeywordEffectIds.ShackleResist);
            Assert.AreEqual("kw_flat_dmg_up", KeywordEffectIds.FlatDamageUp);
            Assert.AreEqual("kw_flat_dmg_down", KeywordEffectIds.FlatDamageDown);

            IReadOnlyDictionary<string, EffectDefinition> defs = EffectDefinition.CreateAllEffectDefinitions();
            Assert.AreEqual(27, defs.Count);
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.FlatDamageUp), "缺少固伤提升效果定义");
            Assert.IsTrue(defs.ContainsKey(KeywordEffectIds.FlatDamageDown), "缺少固伤降低效果定义");
            Assert.AreEqual("固伤提升", defs[KeywordEffectIds.FlatDamageUp].DisplayName);
            Assert.AreEqual("固伤降低", defs[KeywordEffectIds.FlatDamageDown].DisplayName);
            Assert.AreEqual(DamageModifierChannel.OutgoingDamage, defs[KeywordEffectIds.FlatDamageUp].Channel);
            Assert.AreEqual(DamageModifierChannel.IncomingDamage, defs[KeywordEffectIds.FlatDamageDown].Channel);
            Assert.IsTrue(defs[KeywordEffectIds.FlatDamageUp].IsStackable);
            Assert.IsTrue(defs[KeywordEffectIds.FlatDamageDown].IsStackable);
            Assert.IsFalse(defs[KeywordEffectIds.FlatDamageUp].IsOneShot);
            Assert.IsFalse(defs[KeywordEffectIds.FlatDamageDown].IsOneShot);
        }

        // ==================================================================
        // Part 2: 解析器与 FocusMode 工具
        // ==================================================================

        [Test]
        public void KeywordTextParser_ParsesFocusModes_AndRejectsInvalidFocusSuffix()
        {
            var parser = new KeywordTextParser(KeywordCatalog.CreateDefault());

            foreach ((string chinese, FocusMode expected) in new[]
                     {
                         ("全体", FocusMode.All),
                         ("横向", FocusMode.Horizontal),
                         ("纵向", FocusMode.Vertical)
                     })
            {
                string text = $"保护队友并【集中-{chinese}】。";
                KeywordParseResult parsed = parser.Parse(text);
                Assert.AreEqual(1, parsed.Keywords.Count, "集中模式令牌应命中 1 项：" + text);
                Assert.AreEqual("kw_focus_redirect", parsed.Keywords[0].Id);

                KeywordTextToken token = parsed.Tokens.Single(t => t.IsKeyword);
                Assert.AreEqual("【集中-" + chinese + "】", token.Text);
                Assert.AreEqual(expected, token.FocusMode, "FocusMode 解析不正确：" + chinese);
                Assert.IsTrue(token.HasFocusMode);
                Assert.IsTrue(token.HasValueSuffix);
                Assert.AreEqual(chinese, token.RawValueSuffix);
                Assert.IsNull(token.NumericValue);
                Assert.AreEqual(ElementType.None, token.ElementValue);
                Assert.AreEqual(text, string.Concat(parsed.Tokens.Select(t => t.Text)));
                StringAssert.Contains("将" + chinese + "范围队友", token.FormattedDescription);
            }

            // 无参数 【集中】 依然命中，但不带模式与后缀
            KeywordParseResult plain = parser.Parse("【集中】");
            Assert.AreEqual(1, plain.Keywords.Count);
            Assert.AreEqual("kw_focus_redirect", plain.Keywords[0].Id);
            Assert.AreEqual(FocusMode.None, plain.Tokens.Single(t => t.IsKeyword).FocusMode);
            Assert.IsFalse(plain.Tokens.Single(t => t.IsKeyword).HasFocusMode);
            Assert.IsFalse(plain.Tokens.Single(t => t.IsKeyword).HasValueSuffix);

            // 非法模式后缀不误命中
            foreach (string invalid in new[] { "【集中-斜向】", "【集中-】", "【集中-全体-横向】", "【集中-2】", "【集中-水】" })
            {
                KeywordParseResult bad = parser.Parse(invalid);
                Assert.AreEqual(0, bad.Keywords.Count, "非法集中参数不应命中：" + invalid);
                Assert.IsFalse(bad.Tokens.Any(t => t.IsKeyword), "非法集中参数不得产生词条令牌：" + invalid);
            }

            // TryExtractFocusMode：取首个有效集中参数，非法文本返回 false
            Assert.IsTrue(parser.TryExtractFocusMode("【集中-横向】后接【集中-纵向】", out FocusMode firstMode));
            Assert.AreEqual(FocusMode.Horizontal, firstMode);
            Assert.IsTrue(parser.TryExtractFocusMode("【集中-全体】", out FocusMode allMode));
            Assert.AreEqual(FocusMode.All, allMode);
            Assert.IsFalse(parser.TryExtractFocusMode("【集中-斜向】", out FocusMode badMode));
            Assert.AreEqual(FocusMode.None, badMode);
            Assert.IsFalse(parser.TryExtractFocusMode("普通文本【连击-1】", out _));
            Assert.IsFalse(parser.TryExtractFocusMode(null, out _));
            Assert.IsFalse(parser.TryExtractFocusMode("   ", out _));
        }

        [Test]
        public void KeywordTextParser_ParsesIntegerParameterTokens_ForT23Keywords()
        {
            var parser = new KeywordTextParser(KeywordCatalog.CreateDefault());
            const string text = "发动【连击-1】并触发【群攻-2】，附带【固伤提升-20】与【固伤降低-15】。";

            KeywordParseResult parsed = parser.Parse(text);
            Assert.AreEqual(4, parsed.Keywords.Count);
            Assert.AreEqual(text, string.Concat(parsed.Tokens.Select(t => t.Text)));

            KeywordTextToken[] tokens = parsed.Tokens.Where(t => t.IsKeyword).ToArray();
            Assert.AreEqual(4, tokens.Length);

            Assert.AreEqual("kw_multi_hit", tokens[0].Keyword.Id);
            Assert.AreEqual(1, tokens[0].NumericValue);
            Assert.AreEqual("1", tokens[0].RawValueSuffix);
            Assert.IsTrue(tokens[0].HasValueSuffix);
            Assert.AreEqual("本次攻击额外对当前主目标追加攻击 1 次", tokens[0].FormattedDescription);

            Assert.AreEqual("kw_aoe_extra", tokens[1].Keyword.Id);
            Assert.AreEqual(2, tokens[1].NumericValue);
            Assert.AreEqual("额外延伸 2 份等额倍率至其他存活敌方（人数不足时溢出倍率累加到最前方目标）", tokens[1].FormattedDescription);

            Assert.AreEqual("kw_flat_dmg_up", tokens[2].Keyword.Id);
            Assert.AreEqual(20, tokens[2].NumericValue);
            Assert.AreEqual("伤害固定提升 20 点", tokens[2].FormattedDescription);

            Assert.AreEqual("kw_flat_dmg_down", tokens[3].Keyword.Id);
            Assert.AreEqual(15, tokens[3].NumericValue);
            Assert.AreEqual("伤害固定降低 15 点（最低降至 0）", tokens[3].FormattedDescription);

            // 全部 10 项新词条的 【显示名】 基础令牌均可被唯一解析
            foreach ((string id, string displayName, _, _) in ExpectedT23Keywords)
            {
                KeywordParseResult single = parser.Parse("【" + displayName + "】");
                Assert.AreEqual(1, single.Keywords.Count, "基础令牌未命中：" + displayName);
                Assert.AreEqual(id, single.Keywords[0].Id, "基础令牌映射错误：" + displayName);
                Assert.AreEqual("【" + displayName + "】", single.Tokens.Single(t => t.IsKeyword).Text);
            }
        }

        [Test]
        public void FocusModeUtility_ParsesFormatsAndValidates()
        {
            Assert.IsTrue(FocusModeUtility.TryParseChinese("全体", out FocusMode all));
            Assert.AreEqual(FocusMode.All, all);
            Assert.IsTrue(FocusModeUtility.TryParseChinese(" 横向 ", out FocusMode horizontal));
            Assert.AreEqual(FocusMode.Horizontal, horizontal);
            Assert.IsTrue(FocusModeUtility.TryParseChinese("纵向", out FocusMode vertical));
            Assert.AreEqual(FocusMode.Vertical, vertical);

            Assert.IsFalse(FocusModeUtility.TryParseChinese(null, out FocusMode none1));
            Assert.AreEqual(FocusMode.None, none1);
            Assert.IsFalse(FocusModeUtility.TryParseChinese("", out _));
            Assert.IsFalse(FocusModeUtility.TryParseChinese("斜向", out _));
            Assert.IsFalse(FocusModeUtility.TryParseChinese("全体队友", out _));

            Assert.AreEqual("全体", FocusModeUtility.FormatDisplayName(FocusMode.All));
            Assert.AreEqual("横向", FocusModeUtility.FormatDisplayName(FocusMode.Horizontal));
            Assert.AreEqual("纵向", FocusModeUtility.FormatDisplayName(FocusMode.Vertical));
            Assert.AreEqual("无", FocusModeUtility.FormatDisplayName(FocusMode.None));

            foreach (FocusMode mode in Enum.GetValues(typeof(FocusMode)))
            {
                Assert.DoesNotThrow(() => FocusModeUtility.Validate(mode, nameof(mode)));
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => FocusModeUtility.Validate((FocusMode)99, "mode"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeywordTextToken("【集中】", null, null, null, ElementType.None, (FocusMode)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeywordTextToken("【元素】", null, null, null, (ElementType)99));
        }

        // ==================================================================
        // Part 3: CharacterBase 状态模型
        // ==================================================================

        [Test]
        public void CharacterBase_AssistReserve_StacksConsumesAndValidates()
        {
            CharacterBase unit = CreateUnit("AR_UNIT", TeamSide.Player, 1, maxHp: 200);

            Assert.AreEqual(0, unit.AssistReserveStacks);
            Assert.IsFalse(unit.ConsumeAssistReserve(), "无层数时不可消耗");

            Assert.AreEqual(2, unit.AddAssistReserve(2), "AddAssistReserve 返回本次实际增加层数");
            Assert.AreEqual(2, unit.AddAssistReserve(2));
            Assert.AreEqual(4, unit.AssistReserveStacks);
            Assert.AreEqual(0, unit.AddAssistReserve(0));

            Assert.IsTrue(unit.ConsumeAssistReserve());
            Assert.AreEqual(3, unit.AssistReserveStacks);
            Assert.IsTrue(unit.ConsumeAssistReserve());
            Assert.AreEqual(2, unit.AssistReserveStacks);

            unit.ClearAssistReserve();
            Assert.AreEqual(0, unit.AssistReserveStacks);
            Assert.IsFalse(unit.ConsumeAssistReserve());

            Assert.Throws<ArgumentOutOfRangeException>(() => unit.AddAssistReserve(-1));

            CharacterBase dead = CreateUnit("AR_DEAD", TeamSide.Player, 2, maxHp: 100);
            dead.TakeDamage(999);
            Assert.IsFalse(dead.IsAlive);
            Assert.AreEqual(0, dead.AddAssistReserve(3), "阵亡单位不获得连携储备");
            Assert.AreEqual(0, dead.AssistReserveStacks);
        }

        [Test]
        public void CharacterBase_Focus_ApplySinglePerTeamAndClearOnDeath()
        {
            CharacterBase a = CreateUnit("FC_A", TeamSide.Player, 1);
            CharacterBase b = CreateUnit("FC_B", TeamSide.Player, 2);
            CharacterBase enemy = CreateUnit("FC_ENEMY_UNIT", TeamSide.Enemy, 1);

            Assert.AreEqual(FocusMode.None, a.FocusMode);
            Assert.IsFalse(a.HasFocus);

            a.ApplyFocus(FocusMode.All);
            Assert.AreEqual(FocusMode.All, a.FocusMode);
            Assert.IsTrue(a.HasFocus);

            // 同阵营施加新集中：先清除旧持有者，再挂载新持有者
            var team = new ICharacterBase[] { a, b };
            enemy.ApplyFocus(FocusMode.Vertical);
            CharacterBase.ApplyTeamFocus(b, FocusMode.Horizontal, team);
            Assert.AreEqual(FocusMode.None, a.FocusMode, "同阵营旧持有者应被覆盖清除");
            Assert.IsFalse(a.HasFocus);
            Assert.AreEqual(FocusMode.Horizontal, b.FocusMode);
            Assert.AreEqual(FocusMode.Vertical, enemy.FocusMode, "不同阵营的集中互不影响");

            // 传入 None 等价于清除
            b.ApplyFocus(FocusMode.None);
            Assert.AreEqual(FocusMode.None, b.FocusMode);
            b.ClearFocus();

            Assert.Throws<ArgumentOutOfRangeException>(() => a.ApplyFocus((FocusMode)99));
            Assert.Throws<ArgumentNullException>(() => CharacterBase.ApplyTeamFocus(null, FocusMode.All, team));
            Assert.Throws<ArgumentOutOfRangeException>(() => CharacterBase.ApplyTeamFocus(a, (FocusMode)99, team));

            // 阵亡单位不可获得集中，且死亡后自动清除已有集中
            CharacterBase deadBefore = CreateUnit("FC_DEAD_BEFORE", TeamSide.Player, 3, maxHp: 100);
            deadBefore.TakeDamage(999);
            deadBefore.ApplyFocus(FocusMode.All);
            Assert.AreEqual(FocusMode.None, deadBefore.FocusMode, "阵亡单位不可获得集中");

            a.ApplyFocus(FocusMode.All);
            a.TakeDamage(999);
            Assert.IsFalse(a.IsAlive);
            Assert.AreEqual(FocusMode.None, a.FocusMode, "阵亡时自动清除集中");
        }

        [Test]
        public void CharacterBase_PointReserve_CapsAtOneLayerAndFillsUltimatePoints()
        {
            CharacterBase unit = CreateUnit("PR_UNIT", TeamSide.Player, 1, maxHp: 200, maxUltimatePoints: 4);

            Assert.IsFalse(unit.HasPointReserve);
            Assert.AreEqual(0, unit.CurrentUltimatePoints);

            unit.ApplyPointReserve();
            Assert.IsTrue(unit.HasPointReserve);
            unit.ApplyPointReserve();
            Assert.IsTrue(unit.HasPointReserve, "点数储备上限为 1 层，重复施加不叠加");

            Assert.IsTrue(unit.ConsumePointReserveOnTurnStart());
            Assert.IsFalse(unit.HasPointReserve);
            Assert.AreEqual(4, unit.CurrentUltimatePoints);
            Assert.IsTrue(unit.IsUltimateReady);

            // 仅 1 层：第二次出手前不再触发
            Assert.IsFalse(unit.ConsumePointReserveOnTurnStart());
            Assert.AreEqual(4, unit.CurrentUltimatePoints);

            // 已持有部分点数时补满至上限而非溢出
            CharacterBase partial = CreateUnit("PR_PARTIAL", TeamSide.Player, 2, maxHp: 200, maxUltimatePoints: 4);
            partial.GainUltimatePoints(2);
            partial.ApplyPointReserve();
            Assert.IsTrue(partial.ConsumePointReserveOnTurnStart());
            Assert.AreEqual(4, partial.CurrentUltimatePoints);

            unit.ClearPointReserve();
            Assert.IsFalse(unit.HasPointReserve);

            CharacterBase dead = CreateUnit("PR_DEAD", TeamSide.Player, 3, maxHp: 100, maxUltimatePoints: 4);
            dead.TakeDamage(999);
            dead.ApplyPointReserve();
            Assert.IsFalse(dead.HasPointReserve, "阵亡单位不可获得点数储备");
            Assert.IsFalse(dead.ConsumePointReserveOnTurnStart());
        }

        [Test]
        public void CharacterBase_SpiritShackle_CapsAtOneLayerNotCryoBase_AndResistConsumesToImmunize()
        {
            CharacterBase unit = CreateUnit("SS_UNIT", TeamSide.Player, 1, maxHp: 300);

            Assert.IsFalse(unit.IsSpiritShackled);
            Assert.IsTrue(unit.ApplySpiritShackle());
            Assert.IsTrue(unit.IsSpiritShackled);
            Assert.IsTrue(unit.ApplySpiritShackle(), "重复施加仍保持 1 层灵力枷锁");
            Assert.IsTrue(unit.IsSpiritShackled);
            Assert.IsFalse(unit.IsFrozen);
            Assert.AreEqual(ElementType.None, unit.EffectiveAttachedElement, "灵力枷锁不得充当冰元素底");

            // 已有元素附着时不被灵力枷锁改写为冰
            unit.ApplyElementAttachment(ElementType.Pyro);
            Assert.AreEqual(ElementType.Pyro, unit.EffectiveAttachedElement);
            Assert.AreEqual(ElementType.Pyro, unit.AttachedElement);

            Assert.IsTrue(unit.ConsumeSpiritShackleOnTurnStart());
            Assert.IsFalse(unit.IsSpiritShackled, "跳过出手后解除灵力枷锁");
            Assert.IsFalse(unit.ConsumeSpiritShackleOnTurnStart());

            // 枷锁抵抗可叠加，每次施加自动消耗 1 层完全免疫
            CharacterBase resistUnit = CreateUnit("SS_RESIST", TeamSide.Player, 2, maxHp: 300);
            Assert.AreEqual(0, resistUnit.ShackleResistStacks);
            Assert.AreEqual(2, resistUnit.AddShackleResist(2), "AddShackleResist 返回本次实际增加层数");
            Assert.AreEqual(2, resistUnit.AddShackleResist(2));
            Assert.AreEqual(4, resistUnit.ShackleResistStacks);
            Assert.AreEqual(0, resistUnit.AddShackleResist(0));
            resistUnit.ClearShackleResist();
            Assert.AreEqual(0, resistUnit.ShackleResistStacks);

            Assert.AreEqual(2, resistUnit.AddShackleResist(2));
            Assert.IsFalse(resistUnit.ApplySpiritShackle(), "第 1 层抵抗免疫首次枷锁");
            Assert.IsFalse(resistUnit.IsSpiritShackled);
            Assert.AreEqual(1, resistUnit.ShackleResistStacks);
            Assert.IsFalse(resistUnit.ApplySpiritShackle(), "第 2 层抵抗免疫第二次枷锁");
            Assert.IsFalse(resistUnit.IsSpiritShackled);
            Assert.AreEqual(0, resistUnit.ShackleResistStacks);
            Assert.IsTrue(resistUnit.ApplySpiritShackle(), "抵抗耗尽后枷锁生效");
            Assert.IsTrue(resistUnit.IsSpiritShackled);

            Assert.Throws<ArgumentOutOfRangeException>(() => resistUnit.AddShackleResist(-1));

            CharacterBase dead = CreateUnit("SS_DEAD", TeamSide.Player, 3, maxHp: 100);
            dead.TakeDamage(999);
            Assert.AreEqual(0, dead.AddShackleResist(2));
            Assert.IsFalse(dead.ApplySpiritShackle(), "阵亡单位不可被施加灵力枷锁");
            Assert.IsFalse(dead.IsSpiritShackled);
        }

        [Test]
        public void CharacterBase_DeathCleanup_ResetsAllTacticalStatuses()
        {
            CharacterBase unit = CreateUnit("AC_UNIT", TeamSide.Player, 1, maxHp: 200, maxUltimatePoints: 3);
            unit.AddAssistReserve(2);
            unit.ApplyFocus(FocusMode.Vertical);
            unit.ApplyPointReserve();
            Assert.IsTrue(unit.ApplySpiritShackle());
            unit.AddShackleResist(3);

            unit.TakeDamage(999);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0, unit.AssistReserveStacks);
            Assert.AreEqual(FocusMode.None, unit.FocusMode);
            Assert.IsFalse(unit.HasPointReserve);
            Assert.IsFalse(unit.IsSpiritShackled);
            Assert.AreEqual(0, unit.ShackleResistStacks);
        }

        // ==================================================================
        // Part 4: 固伤提升 / 固伤降低
        // ==================================================================

        [Test]
        public void FlatDamage_AddsAfterMultipliers_AndClampsToZero()
        {
            CharacterBase attacker = CreateUnit("FD_ATK", TeamSide.Player, 1);
            CharacterBase defender = CreateUnit("FD_DEF", TeamSide.Enemy, 1);

            KeywordDamageModifier upMod = KeywordDamageModifier.FlatDamageUp("FD_ATK", 20);
            KeywordDamageModifier downMod = KeywordDamageModifier.FlatDamageDown("FD_DEF", 15);
            Assert.AreEqual(DamageModifierChannel.OutgoingDamage, upMod.Channel);
            Assert.AreEqual(DamageModifierChannel.IncomingDamage, downMod.Channel);
            Assert.AreEqual(KeywordEffectIds.FlatDamageUp, upMod.EffectId);
            Assert.AreEqual(KeywordEffectIds.FlatDamageDown, downMod.EffectId);
            Assert.AreEqual("固伤提升", upMod.DisplayName);
            Assert.AreEqual("固伤降低", downMod.DisplayName);
            Assert.IsFalse(upMod.IsOneShot);
            Assert.IsFalse(downMod.IsOneShot);
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.FlatDamageUp("FD_ATK", 20, channelOverride: (DamageModifierChannel)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeywordDamageModifier.FlatDamageDown("FD_DEF", 15, channelOverride: (DamageModifierChannel)99));

            // 单次固定 +20 与叠层 +40
            var upResolver = new EffectResolver();
            upResolver.AddModifier(KeywordDamageModifier.FlatDamageUp("FD_ATK", 20));
            DamageResolutionResult upResult = upResolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(120, upResult.FinalDamage);
            Assert.AreEqual(20, upResult.FlatDamageUp);
            Assert.AreEqual(0, upResult.FlatDamageDown);
            CollectionAssert.Contains(upResult.AppliedTags.ToArray(), "固伤提升");

            var stackResolver = new EffectResolver();
            stackResolver.AddModifier(KeywordDamageModifier.FlatDamageUp("FD_ATK", 20, stacks: 2));
            DamageResolutionResult stackResult = stackResolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(140, stackResult.FinalDamage);
            Assert.AreEqual(40, stackResult.FlatDamageUp);

            // 受击方绑定：自身为受击方时固定降低，反向出手不生效
            var downResolver = new EffectResolver();
            downResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FD_DEF", 15));
            DamageResolutionResult downResult = downResolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(85, downResult.FinalDamage);
            Assert.AreEqual(15, downResult.FlatDamageDown);
            CollectionAssert.Contains(downResult.AppliedTags.ToArray(), "固伤降低");
            DamageResolutionResult reverseResult = downResolver.ResolveDamage(defender, attacker, 100);
            Assert.AreEqual(100, reverseResult.FinalDamage);
            Assert.IsFalse(reverseResult.HasModifiersApplied);

            // 乘区之后执行：100 * 1.5 + 20 - 15 = 155（而非 (100+20-15) * 1.5）
            var stageResolver = new EffectResolver();
            stageResolver.AddKeywordEffect(KeywordEffectIds.DamageUp, "FD_ATK", 0.5);
            stageResolver.AddModifier(KeywordDamageModifier.FlatDamageUp("FD_ATK", 20));
            stageResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FD_DEF", 15));
            DamageResolutionResult stageResult = stageResolver.ResolveDamage(attacker, defender, 100);
            Assert.AreEqual(1.5, stageResult.NetMultiplier, 1e-9);
            Assert.AreEqual(155, stageResult.FinalDamage);
            CollectionAssert.AreEquivalent(new[] { "伤害提升", "固伤提升", "固伤降低" }, stageResult.AppliedTags.ToArray());

            // 最低钳制为 0，不出现负伤害
            var clampResolver = new EffectResolver();
            clampResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FD_DEF", 50));
            DamageResolutionResult clampResult = clampResolver.ResolveDamage(attacker, defender, 10);
            Assert.AreEqual(0, clampResult.FinalDamage);
            Assert.AreEqual(50, clampResult.FlatDamageDown);

            var equalResolver = new EffectResolver();
            equalResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FD_DEF", 100));
            Assert.AreEqual(0, equalResolver.ResolveDamage(attacker, defender, 100).FinalDamage);

            Assert.AreEqual(105, EffectResolver.ApplyFlatDamageModifiers(100, 20, 15));
            Assert.AreEqual(0, EffectResolver.ApplyFlatDamageModifiers(10, 0, 999));
            Assert.AreEqual(0, EffectResolver.ApplyFlatDamageModifiers(0, 0, 0));
            Assert.AreEqual(20, EffectResolver.ApplyFlatDamageModifiers(0, 20, 0));
            Assert.AreEqual(int.MaxValue, EffectResolver.ApplyFlatDamageModifiers(int.MaxValue, 100, 0));
        }

        [Test]
        public void FlatDamage_ChannelOverride_AndContextValidation()
        {
            CharacterBase attacker = CreateUnit("FO_ATK", TeamSide.Player, 1);
            CharacterBase defender = CreateUnit("FO_DEF", TeamSide.Enemy, 1);

            // channelOverride 可将固伤提升改绑受击端、将固伤降低改绑攻击端
            var incomingUpResolver = new EffectResolver();
            incomingUpResolver.AddModifier(KeywordDamageModifier.FlatDamageUp("FO_DEF", 25, channelOverride: DamageModifierChannel.IncomingDamage));
            Assert.AreEqual(125, incomingUpResolver.ResolveDamage(attacker, defender, 100).FinalDamage);
            Assert.AreEqual(100, incomingUpResolver.ResolveDamage(defender, attacker, 100).FinalDamage);

            var outgoingDownResolver = new EffectResolver();
            outgoingDownResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FO_ATK", 30, channelOverride: DamageModifierChannel.OutgoingDamage));
            Assert.AreEqual(70, outgoingDownResolver.ResolveDamage(attacker, defender, 100).FinalDamage);
            Assert.AreEqual(100, outgoingDownResolver.ResolveDamage(defender, attacker, 100).FinalDamage);

            var context = new DamageModifierContext(attacker, defender, 100);
            context.AddFlatDamageUp(20);
            context.AddFlatDamageUp(5);
            context.AddFlatDamageDown(15);
            Assert.AreEqual(25, context.FlatDamageUp);
            Assert.AreEqual(15, context.FlatDamageDown);
            Assert.Throws<ArgumentOutOfRangeException>(() => context.AddFlatDamageUp(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => context.AddFlatDamageDown(-1));
            Assert.Throws<ArgumentNullException>(() => new DamageModifierContext(null, defender, 100));
            Assert.Throws<ArgumentNullException>(() => new DamageModifierContext(attacker, null, 100));
        }

        // ==================================================================
        // Part 5: BattlePipeline 全链路
        // ==================================================================

        [Test]
        public void BattlePipeline_MultiHit_StrikesPrimaryTargetOnceMore()
        {
            CharacterBase actor = CreateUnit("MH_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase target = CreateUnit("MH_TGT", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitMultiHitCount("MH_ACT", 1);
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });

            var records = CollectActions(pipeline, "MH_ACT");
            Assert.IsTrue(pipeline.StepRound());

            Assert.AreEqual(2, records.Count, "【连击-1】应额外对主目标追加 1 次攻击");
            Assert.AreEqual("MH_TGT", records[0].TargetId);
            Assert.AreEqual("MH_TGT", records[1].TargetId);
            Assert.AreEqual(100, records[0].ActualDamage);
            Assert.AreEqual(100, records[1].ActualDamage);
            Assert.IsFalse(records[0].TriggerTags.Contains("连击"), "主命中不应标记连击");
            Assert.IsTrue(records[1].TriggerTags.Contains("连击"), "追加攻击应标记连击");
            Assert.AreEqual(4800, target.CurrentHp);

            // 配置校验
            Assert.Throws<ArgumentException>(() => pipeline.SetUnitMultiHitCount(" ", 1));
            Assert.Throws<ArgumentException>(() => pipeline.SetUnitMultiHitCount(null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.SetUnitMultiHitCount("MH_ACT", -1));

            // 传入 0 移除配置，恢复单次出手
            pipeline.SetUnitMultiHitCount("MH_ACT", 0);
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            pipeline.ClearUnitMultiHitCounts();
        }

        [Test]
        public void BattlePipeline_MultiHit_ReadsProfileKeywordWhenNotConfigured()
        {
            CharacterProfile profile = CreateProfile(basicAttackDescription: "对目标造成伤害并发动【连击-1】。");
            CharacterBase actor = CreateUnit("MP_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20, profile: profile);
            CharacterBase target = CreateUnit("MP_TGT", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });

            var records = CollectActions(pipeline, "MP_ACT");
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, records.Count, "档案普攻描述中的 【连击-1】 应生效");
            Assert.IsTrue(records[1].TriggerTags.Contains("连击"));
            Assert.AreEqual(4800, target.CurrentHp);
        }

        [Test]
        public void BattlePipeline_AoeExtra_PicksDistinctOtherEnemiesWithoutReplacement()
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);

            for (int seed = 1; seed <= 12; seed++)
            {
                CharacterBase actor = CreateUnit("AE_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
                var enemies = new ICharacterBase[]
                {
                    CreateUnit("AE_E1", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1),
                    CreateUnit("AE_E2", TeamSide.Enemy, 2, maxHp: 5000, atk: 0, spd: 1),
                    CreateUnit("AE_E3", TeamSide.Enemy, 3, maxHp: 5000, atk: 0, spd: 1),
                    CreateUnit("AE_E4", TeamSide.Enemy, 4, maxHp: 5000, atk: 0, spd: 1)
                };

                BattlePipeline pipeline = CreatePipeline(seed);
                pipeline.SetUnitAoeExtraCount("AE_ACT", 2);
                pipeline.Initialize(new ICharacterBase[] { actor }, enemies);

                var records = CollectActions(pipeline, "AE_ACT");
                Assert.IsTrue(pipeline.StepRound(), "seed=" + seed);

                Assert.AreEqual(3, records.Count, "1 次主命中 + 2 次群攻额外命中 (seed=" + seed + ")");
                Assert.AreEqual("AE_E1", records[0].TargetId, "主目标应为最前方 AE_E1 (seed=" + seed + ")");

                string[] aoeTargets = records.Skip(1).Select(r => r.TargetId).ToArray();
                Assert.AreEqual(2, aoeTargets.Length);
                Assert.AreEqual(2, aoeTargets.Distinct(StringComparer.Ordinal).Count(), "群攻不得重复命中同一敌方 (seed=" + seed + ")");
                Assert.IsFalse(aoeTargets.Contains("AE_E1"), "群攻不得再次随机命中主目标 (seed=" + seed + ")");
                CollectionAssert.IsSubsetOf(aoeTargets, new[] { "AE_E2", "AE_E3", "AE_E4" });
                foreach (BattleActionRecord aoeRecord in records.Skip(1))
                {
                    Assert.IsTrue(aoeRecord.TriggerTags.Contains("群攻"), "额外目标应标记群攻");
                    Assert.AreEqual(100, aoeRecord.ActualDamage);
                }

                signatures.Add(string.Join(",", aoeTargets));
            }

            Assert.GreaterOrEqual(signatures.Count, 2, "群攻随机抽取应随种子变化而非固定选择相同目标");
        }

        [Test]
        public void BattlePipeline_AoeExtra_OverflowHitsFrontmostAliveEnemy()
        {
            CharacterBase actor = CreateUnit("AO_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase front = CreateUnit("AO_E1", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);
            CharacterBase other = CreateUnit("AO_E4", TeamSide.Enemy, 4, maxHp: 5000, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.SetUnitAoeExtraCount("AO_ACT", 5);
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { front, other });

            var records = CollectActions(pipeline, "AO_ACT");
            Assert.IsTrue(pipeline.StepRound());

            // T38 倍率延伸：基础 100% + 群攻-5（共 6 份倍率）；2 名敌方 -> 另一敌方 AO_E4 吃 1 份（100%），溢出 4 份全部累加到最前方 AO_E1（1+4=500%）
            Assert.AreEqual(2, records.Count, "T38 倍率延伸后每名实际承伤单位仅按合并倍率结算 1 次");
            Assert.AreEqual("AO_E1", records[0].TargetId);
            Assert.AreEqual(500, records[0].ActualDamage, "最前方 AO_E1 应合并承受主倍率 100% + 溢出 400% = 500% 伤害");
            Assert.IsTrue(records[0].TriggerTags.Contains("群攻"), "吸收溢出倍率的最前方目标应携带群攻标签");
            Assert.AreEqual("AO_E4", records[1].TargetId);
            Assert.AreEqual(100, records[1].ActualDamage, "另一敌方 AO_E4 应承受 100% 伤害");
            Assert.IsTrue(records[1].TriggerTags.Contains("群攻"));
            Assert.AreEqual(4500, front.CurrentHp);
            Assert.AreEqual(4900, other.CurrentHp);

            // 配置校验与 0 清除
            Assert.Throws<ArgumentException>(() => pipeline.SetUnitAoeExtraCount("", 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.SetUnitAoeExtraCount("AO_ACT", -1));
            pipeline.SetUnitAoeExtraCount("AO_ACT", 0);
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            pipeline.ClearUnitAoeExtraCounts();
        }

        [Test]
        public void BattlePipeline_AoeExtra_ReadsProfileKeywordWhenNotConfigured()
        {
            CharacterProfile profile = CreateProfile(basicAttackDescription: "横扫敌人并触发【群攻-1】。");
            CharacterBase actor = CreateUnit("AP_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20, profile: profile);
            var enemies = new ICharacterBase[]
            {
                CreateUnit("AP_E1", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1),
                CreateUnit("AP_E2", TeamSide.Enemy, 2, maxHp: 5000, atk: 0, spd: 1),
                CreateUnit("AP_E3", TeamSide.Enemy, 3, maxHp: 5000, atk: 0, spd: 1)
            };

            BattlePipeline pipeline = CreatePipeline(seed: 7);
            pipeline.Initialize(new ICharacterBase[] { actor }, enemies);

            var records = CollectActions(pipeline, "AP_ACT");
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, records.Count, "档案普攻描述中的 【群攻-1】 应生效");
            Assert.AreEqual("AP_E1", records[0].TargetId);
            Assert.IsTrue(records[1].TriggerTags.Contains("群攻"));
            Assert.AreNotEqual("AP_E1", records[1].TargetId);
        }

        [Test]
        public void BattlePipeline_AssistReserve_ConsumesOneStackPerOwnAction_AndTriggersAssist()
        {
            CharacterBase actor = CreateUnit("AR_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase target = CreateUnit("AR_TGT", TeamSide.Enemy, 1, maxHp: 10000, atk: 0, spd: 1);
            actor.AddAssistReserve(3);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });

            var records = CollectActions(pipeline, "AR_ACT");

            // 第 1 回合：3 层 -> 消耗 1 层触发 1 次连携（即使仍剩 2 层也不连环耗尽）
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, records.Count);
            Assert.AreEqual("AR_TGT", records[0].TargetId);
            Assert.AreEqual("AR_TGT", records[1].TargetId);
            Assert.IsFalse(records[0].TriggerTags.Contains("连携"));
            Assert.IsTrue(records[1].TriggerTags.Contains("连携"));
            Assert.IsTrue(records[1].TriggerTags.Contains("连携储备"));
            Assert.AreEqual(2, actor.AssistReserveStacks);

            // 第 2 回合：2 层 -> 1 层
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, records.Count);
            Assert.IsTrue(records[1].TriggerTags.Contains("连携"));
            Assert.AreEqual(1, actor.AssistReserveStacks);

            // 第 3 回合：1 层 -> 0 层
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, records.Count);
            Assert.AreEqual(0, actor.AssistReserveStacks);

            // 第 4 回合：无储备，仅常规出手 1 次
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            Assert.IsFalse(records[0].TriggerTags.Contains("连携"));

            Assert.AreEqual(7, pipeline.ActionLog.Count(r => string.Equals(r.ActorId, "AR_ACT", StringComparison.Ordinal)));
            Assert.AreEqual(9300, target.CurrentHp, "7 次 100 伤害后目标剩余 9300 HP");
        }

        [Test]
        public void BattlePipeline_AssistDepth_CapsAtMaxAssistDepthAndResetsNextTurn()
        {
            CharacterBase actor = CreateUnit("AM_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase target = CreateUnit("AM_TGT", TeamSide.Enemy, 1, maxHp: 100000, atk: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });

            for (int i = 0; i < BattlePipeline.MaxAssistsPerUnitPerRound; i++)
            {
                Assert.IsTrue(pipeline.TriggerAssistAttack(actor), "第 " + (i + 1) + " 次连携应在每大回合每角色上限内");
            }

            Assert.IsFalse(pipeline.TriggerAssistAttack(actor), "超过每大回合每角色上限 MaxAssistsPerUnitPerRound(4) 后必须拒绝触发");
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound, pipeline.GetUnitAssistCountInCurrentRound("AM_ACT"));
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound * 100, 100000 - target.CurrentHp);

            // 新一大回合开始时每角色连携计数重置，常规出手不受影响
            var records = CollectActions(pipeline, "AM_ACT");
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            Assert.AreEqual(0, pipeline.GetUnitAssistCountInCurrentRound("AM_ACT"));
            Assert.IsTrue(pipeline.TriggerAssistAttack(actor), "新大回合应重置单角色连携计数上限");
            Assert.AreEqual(1, pipeline.GetUnitAssistCountInCurrentRound("AM_ACT"));
            Assert.IsFalse(pipeline.TriggerAssistAttack(null), "空单位不得触发连携");
        }

        [Test]
        public void BattlePipeline_T23FollowUpKillLastEnemy_RaisesTurnEndedBeforeBattleEnded()
        {
            CharacterBase actor = CreateUnit("KO_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase enemy = CreateUnit("KO_EN", TeamSide.Enemy, 1, maxHp: 150, atk: 0, spd: 1);
            actor.AddAssistReserve(1);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { enemy });

            var order = new List<string>();
            pipeline.ActionExecuted += record => order.Add("ActionExecuted:" + record.ActorId + "->" + record.TargetId);
            actor.TurnEnded += _ => order.Add("TurnEnded:KO_ACT");
            pipeline.BattleEnded += outcome => order.Add("BattleEnded:" + outcome);

            BattleResult result = pipeline.RunToEnd();

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            CollectionAssert.AreEqual(
                new[]
                {
                    "ActionExecuted:KO_ACT->KO_EN",
                    "ActionExecuted:KO_ACT->KO_EN",
                    "TurnEnded:KO_ACT",
                    "BattleEnded:PlayerWin"
                },
                order,
                "主命中 + 连携储备追加击杀最后一个敌方时，BattleEnded 必须在 TurnEnded 之后触发。");
        }

        [Test]
        public void BattlePipeline_FocusAll_RedirectsTeammateDamageToHolder()
        {
            AssertFocusScenario(FocusMode.All, holderSlot: 3, teammateSlot: 1, enemySlot: 1, expectRedirect: true);
        }

        [Test]
        public void BattlePipeline_FocusHorizontal_OnlyCoversSameRow()
        {
            // 九宫格列主序：holder 槽 4(row=0,col=1) 与 teammate 槽 1(row=0,col=0) 同 row -> 覆盖转移
            AssertFocusScenario(FocusMode.Horizontal, holderSlot: 4, teammateSlot: 1, enemySlot: 1, expectRedirect: true);
            // holder 槽 4(row=0) 与 teammate 槽 2(row=1) 不同 row -> 不覆盖
            AssertFocusScenario(FocusMode.Horizontal, holderSlot: 4, teammateSlot: 2, enemySlot: 2, expectRedirect: false);
        }

        [Test]
        public void BattlePipeline_FocusVertical_OnlyCoversSameColumn()
        {
            // 九宫格列主序：holder 槽 2(row=1,col=0) 与 teammate 槽 1(row=0,col=0) 同 col -> 覆盖转移
            AssertFocusScenario(FocusMode.Vertical, holderSlot: 2, teammateSlot: 1, enemySlot: 1, expectRedirect: true);
            // holder 槽 2(col=0) 与 teammate 槽 4(row=0,col=1) 不同 col -> 不覆盖
            AssertFocusScenario(FocusMode.Vertical, holderSlot: 2, teammateSlot: 4, enemySlot: 1, expectRedirect: false);
        }

        [Test]
        public void BattlePipeline_Focus_NewApplicationOverridesOldHolder_AndEmitsEvent()
        {
            CharacterBase a = CreateUnit("FO_A", TeamSide.Player, 1, maxHp: 500, atk: 1, spd: 10);
            CharacterBase b = CreateUnit("FO_B", TeamSide.Player, 2, maxHp: 500, atk: 1, spd: 10);
            CharacterBase enemyHolder = CreateUnit("FO_ENEMY_HOLDER", TeamSide.Enemy, 2, maxHp: 5000, atk: 1, spd: 5);
            CharacterBase enemyOther = CreateUnit("FO_ENEMY_OTHER", TeamSide.Enemy, 1, maxHp: 5000, atk: 1, spd: 5);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(
                new ICharacterBase[] { a, b },
                new ICharacterBase[] { enemyOther, enemyHolder });

            // 预配置敌方集中：Initialize 兜底保证同阵营最多 1 个持有者
            pipeline.ApplyFocus(enemyHolder, FocusMode.All);

            pipeline.ApplyFocus(a, FocusMode.All);
            Assert.AreEqual(FocusMode.All, a.FocusMode);
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                string.Equals(e.AttackerId, "FO_A", StringComparison.Ordinal)
                && e.TriggerTags.Contains("集中")
                && e.TriggerTags.Contains("集中-全体")));

            // 同阵营新施加覆盖旧持有者
            pipeline.ApplyFocus(b, FocusMode.Horizontal);
            Assert.AreEqual(FocusMode.None, a.FocusMode, "旧持有者应被清除");
            Assert.IsFalse(a.HasFocus);
            Assert.AreEqual(FocusMode.Horizontal, b.FocusMode);
            Assert.AreEqual(FocusMode.All, enemyHolder.FocusMode, "敌方集中不得被玩家新施加清除");
            Assert.AreEqual(FocusMode.None, enemyOther.FocusMode);

            // 传入 None 清除当前持有者
            pipeline.ApplyFocus(b, FocusMode.None);
            Assert.AreEqual(FocusMode.None, b.FocusMode);

            Assert.Throws<ArgumentNullException>(() => pipeline.ApplyFocus(null, FocusMode.All));
            Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.ApplyFocus(b, (FocusMode)99));

            // 阵亡持有者不再转移伤害
            CharacterBase holder = CreateUnit("FO_DEAD_HOLDER", TeamSide.Player, 2, maxHp: 100, atk: 1, spd: 1);
            CharacterBase teammate = CreateUnit("FO_TEAM", TeamSide.Player, 1, maxHp: 500, atk: 1, spd: 10);
            CharacterBase enemy = CreateUnit("FO_ATK", TeamSide.Enemy, 1, maxHp: 5000, atk: 100, spd: 20);

            BattlePipeline deadPipeline = CreatePipeline();
            deadPipeline.Initialize(new ICharacterBase[] { holder, teammate }, new ICharacterBase[] { enemy });
            deadPipeline.ApplyFocus(holder, FocusMode.All);
            holder.TakeDamage(999);
            Assert.AreEqual(FocusMode.None, holder.FocusMode, "阵亡时自动清除集中");

            var enemyRecords = CollectActions(deadPipeline, "FO_ATK");
            Assert.IsTrue(deadPipeline.StepRound());
            Assert.AreEqual(1, enemyRecords.Count);
            Assert.AreEqual("FO_TEAM", enemyRecords[0].TargetId, "持有者阵亡后伤害不再转移");
            Assert.IsFalse(enemyRecords[0].TriggerTags.Contains("集中转移"));
            Assert.AreEqual(400, teammate.CurrentHp);
            Assert.AreEqual(0, holder.CurrentHp);
        }

        [Test]
        public void BattlePipeline_PointReserve_FillsUltimateBeforeActionAndTriggersUltimate()
        {
            // 对照组：无点数储备时首次出手不会释放大招
            CharacterBase plainActor = CreateUnit("PU_PLAIN", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20, maxUltimatePoints: 3);
            CharacterBase plainTarget = CreateUnit("PU_PLAIN_TGT", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);
            BattlePipeline plainPipeline = CreatePipeline(enableAutoUltimate: true);
            plainPipeline.Initialize(new ICharacterBase[] { plainActor }, new ICharacterBase[] { plainTarget });
            var plainRecords = CollectActions(plainPipeline, "PU_PLAIN");
            Assert.IsTrue(plainPipeline.StepRound());
            Assert.AreEqual(1, plainRecords.Count);
            Assert.IsFalse(plainRecords[0].IsUltimate, "无点数储备时大招点数不足以释放大招");

            // 实验组：出手前消耗点数储备并充满大招 -> 本次出手立即释放大招
            CharacterBase actor = CreateUnit("PU_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20, maxUltimatePoints: 3);
            CharacterBase target = CreateUnit("PU_TGT", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);
            actor.ApplyPointReserve();
            actor.ApplyPointReserve(); // 重复施加仍只有 1 层

            BattlePipeline pipeline = CreatePipeline(enableAutoUltimate: true);
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { target });
            var records = CollectActions(pipeline, "PU_ACT");

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            Assert.IsTrue(records[0].IsUltimate, "点数储备应在出手前充满大招点数并触发大招");
            Assert.IsTrue(records[0].TriggerTags.Contains("大招"));
            Assert.IsFalse(actor.HasPointReserve, "点数储备消耗后清除");
            Assert.Less(actor.CurrentUltimatePoints, actor.MaxUltimatePoints, "大招释放后应扣减已充满的点数");
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                string.Equals(e.AttackerId, "PU_ACT", StringComparison.Ordinal)
                && e.TriggerTags.Contains("点数储备")));

            // 仅 1 层：下一回合不再充满
            records.Clear();
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            Assert.IsFalse(records[0].IsUltimate, "点数储备为 1 层消耗品，下一回合不再触发");
        }

        [Test]
        public void BattlePipeline_SpiritShackle_SkipsNextActionThenClears()
        {
            CharacterBase actor = CreateUnit("SK_ACT", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase enemy = CreateUnit("SK_EN", TeamSide.Enemy, 1, maxHp: 5000, atk: 50, spd: 1);
            actor.ApplySpiritShackle();

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { enemy });
            var actorRecords = CollectActions(pipeline, "SK_ACT");

            // 第 1 回合：跳过己方出手并解除
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(0, actorRecords.Count, "灵力枷锁应取消本次出手");
            Assert.IsFalse(actor.IsSpiritShackled, "跳过出手后灵力枷锁解除");
            Assert.AreEqual(450, actor.CurrentHp, "敌方正常出手命中 50 伤害");
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                string.Equals(e.AttackerId, "SK_ACT", StringComparison.Ordinal)
                && e.TriggerTags.Contains("灵力枷锁")
                && e.TriggerTags.Contains("跳过出手")));

            // 第 2 回合：恢复常规出手
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, actorRecords.Count, "灵力枷锁解除后恢复正常出手");
            Assert.AreEqual("SK_EN", actorRecords[0].TargetId);
            Assert.AreEqual(4900, enemy.CurrentHp);
        }

        [Test]
        public void BattlePipeline_SpiritShackle_DoesNotActAsCryoBase_NoMeltReaction()
        {
            // 对照组：冻结视同冰底，火攻击触发融化（+100% 伤害）
            CharacterBase frozenAttacker = CreateUnit("SR_FRZ_EN", TeamSide.Enemy, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase frozenTarget = CreateUnit("SR_FRZ_TG", TeamSide.Player, 1, maxHp: 5000, atk: 0, spd: 1);
            frozenTarget.ApplyFreeze();
            BattlePipeline frozenPipeline = CreatePipeline();
            frozenPipeline.SetUnitAttackElement("SR_FRZ_EN", ElementType.Pyro);
            frozenPipeline.Initialize(new ICharacterBase[] { frozenTarget }, new ICharacterBase[] { frozenAttacker });
            var frozenRecords = CollectActions(frozenPipeline, "SR_FRZ_EN");
            Assert.IsTrue(frozenPipeline.StepRound());
            Assert.AreEqual(1, frozenRecords.Count);
            Assert.AreEqual(ElementReactionType.Melt, frozenRecords[0].ReactionType, "冻结应视同冰底并触发融化");
            Assert.IsTrue(frozenRecords[0].TriggerTags.Contains("融化"));
            Assert.AreEqual(200, frozenRecords[0].ActualDamage, "融化使 100 基础伤害翻倍为 200");

            // 实验组：灵力枷锁不等同冰底，火攻击不得触发融化，伤害保持 100
            CharacterBase shackledAttacker = CreateUnit("SR_SH_EN", TeamSide.Enemy, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase shackledTarget = CreateUnit("SR_SH_TG", TeamSide.Player, 1, maxHp: 5000, atk: 0, spd: 1);
            shackledTarget.ApplySpiritShackle();
            BattlePipeline shacklePipeline = CreatePipeline();
            shacklePipeline.SetUnitAttackElement("SR_SH_EN", ElementType.Pyro);
            shacklePipeline.Initialize(new ICharacterBase[] { shackledTarget }, new ICharacterBase[] { shackledAttacker });
            var shackleRecords = CollectActions(shacklePipeline, "SR_SH_EN");

            Assert.IsTrue(shacklePipeline.StepRound());
            Assert.AreEqual(1, shackleRecords.Count);
            Assert.AreEqual(ElementReactionType.None, shackleRecords[0].ReactionType, "灵力枷锁不得充当冰底");
            Assert.IsFalse(shackleRecords[0].TriggerTags.Contains("融化"), "灵力枷锁不得触发融化");
            Assert.AreEqual(100, shackleRecords[0].ActualDamage, "无融化加成时伤害应保持 100");
            Assert.AreEqual(4900, shackledTarget.CurrentHp);
            Assert.IsFalse(shackledTarget.IsSpiritShackled, "受击后己方小回合跳过并解除");
            Assert.IsFalse(shackledTarget.IsFrozen, "灵力枷锁不产生冻结状态");
        }

        [Test]
        public void BattlePipeline_ShackleResist_ConsumesStackAndImmuneWithEvents()
        {
            CharacterBase source = CreateUnit("SRC_EN", TeamSide.Enemy, 1, maxHp: 500, atk: 50, spd: 1);
            CharacterBase target = CreateUnit("SRC_TG", TeamSide.Player, 1, maxHp: 500, atk: 10, spd: 10);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { target }, new ICharacterBase[] { source });

            // 无抵抗：直接挂载
            Assert.IsTrue(pipeline.ApplySpiritShackle(source, target));
            Assert.IsTrue(target.IsSpiritShackled);
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                string.Equals(e.TargetId, "SRC_TG", StringComparison.Ordinal)
                && e.TriggerTags.Contains("灵力枷锁")
                && !e.TriggerTags.Contains("枷锁抵抗")));

            // 清除后用抵抗阻挡：消耗 1 层并记录枷锁抵抗事件
            target.ClearSpiritShackle();
            target.AddShackleResist(2);

            Assert.IsFalse(pipeline.ApplySpiritShackle(source, target));
            Assert.IsFalse(target.IsSpiritShackled, "枷锁抵抗应完全免疫本次灵力枷锁");
            Assert.AreEqual(1, target.ShackleResistStacks);
            Assert.IsTrue(pipeline.CombatEvents.Any(e =>
                string.Equals(e.TargetId, "SRC_TG", StringComparison.Ordinal)
                && e.TriggerTags.Contains("枷锁抵抗")));

            Assert.IsFalse(pipeline.ApplySpiritShackle(source, target));
            Assert.IsFalse(target.IsSpiritShackled);
            Assert.AreEqual(0, target.ShackleResistStacks);

            Assert.IsTrue(pipeline.ApplySpiritShackle(source, target));
            Assert.IsTrue(target.IsSpiritShackled, "抵抗耗尽后枷锁生效");

            Assert.Throws<ArgumentNullException>(() => pipeline.ApplySpiritShackle(source, null));
        }

        [Test]
        public void BattlePipeline_FlatDamageModifiers_ExactAdjustAndClampZero()
        {
            CharacterBase actor = CreateUnit("FP_ATK", TeamSide.Player, 1, maxHp: 500, atk: 100, spd: 20);
            CharacterBase enemy = CreateUnit("FP_DEF", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);

            var resolver = new EffectResolver();
            resolver.AddModifier(KeywordDamageModifier.FlatDamageUp("FP_ATK", 20));
            resolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FP_DEF", 15));

            BattlePipeline pipeline = CreatePipeline(effectResolver: resolver);
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { enemy });

            var records = CollectActions(pipeline, "FP_ATK");
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, records.Count);
            Assert.AreEqual(105, records[0].ActualDamage, "100 + 20 - 15 = 105");
            Assert.IsTrue(records[0].TriggerTags.Contains("固伤提升"));
            Assert.IsTrue(records[0].TriggerTags.Contains("固伤降低"));
            Assert.AreEqual(4895, enemy.CurrentHp);

            // 固伤降低超出基础伤害时钳制为 0（不出现负伤害/反向治疗）
            CharacterBase weakActor = CreateUnit("FP_WEAK", TeamSide.Player, 1, maxHp: 500, atk: 10, spd: 20);
            CharacterBase shieldedEnemy = CreateUnit("FP_TANK", TeamSide.Enemy, 1, maxHp: 5000, atk: 0, spd: 1);
            var clampResolver = new EffectResolver();
            clampResolver.AddModifier(KeywordDamageModifier.FlatDamageDown("FP_TANK", 999));

            BattlePipeline clampPipeline = CreatePipeline(effectResolver: clampResolver);
            clampPipeline.Initialize(new ICharacterBase[] { weakActor }, new ICharacterBase[] { shieldedEnemy });
            var clampRecords = CollectActions(clampPipeline, "FP_WEAK");

            Assert.IsTrue(clampPipeline.StepRound());
            Assert.AreEqual(1, clampRecords.Count);
            Assert.AreEqual(0, clampRecords[0].ActualDamage, "固伤降低最低钳制为 0");
            Assert.AreEqual(CombatEventKind.ZeroDamage, clampRecords[0].EventKind);
            Assert.AreEqual(5000, shieldedEnemy.CurrentHp, "0 伤害不得反向治疗目标");
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static void AssertFocusScenario(
            FocusMode mode,
            int holderSlot,
            int teammateSlot,
            int enemySlot,
            bool expectRedirect)
        {
            const int enemyDamage = 100;
            CharacterBase holder = CreateUnit("FC_HOLDER", TeamSide.Player, holderSlot, maxHp: 500, atk: 1, spd: 10);
            CharacterBase teammate = CreateUnit("FC_TEAM", TeamSide.Player, teammateSlot, maxHp: 500, atk: 1, spd: 10);
            CharacterBase enemy = CreateUnit("FC_ENEMY", TeamSide.Enemy, enemySlot, maxHp: 5000, atk: enemyDamage, spd: 20);

            BattlePipeline pipeline = CreatePipeline();
            pipeline.Initialize(new ICharacterBase[] { holder, teammate }, new ICharacterBase[] { enemy });
            pipeline.ApplyFocus(holder, mode);
            Assert.AreEqual(mode, holder.FocusMode);

            var enemyRecords = CollectActions(pipeline, "FC_ENEMY");
            var passedEvents = new List<BattleCombatEvent>();
            pipeline.CombatEventRecorded += e => passedEvents.Add(e);

            Assert.IsTrue(pipeline.StepRound(), "焦点场景推进失败：" + mode);
            Assert.AreEqual(1, enemyRecords.Count, "敌方每回合应出手 1 次：" + mode);
            BattleActionRecord record = enemyRecords[0];

            if (expectRedirect)
            {
                Assert.AreEqual("FC_HOLDER", record.TargetId, $"模式 {mode} 槽 {holderSlot} 应把队友伤害转移给持有者");
                Assert.IsTrue(record.TriggerTags.Contains("集中转移"), "转移伤害应标记集中转移");
                Assert.AreEqual(500 - enemyDamage, holder.CurrentHp, "持有者承受转移伤害");
                Assert.AreEqual(500, teammate.CurrentHp, "被保护队友不得掉血");
                Assert.IsTrue(passedEvents.Any(e =>
                    string.Equals(e.TargetId, "FC_HOLDER", StringComparison.Ordinal)
                    && e.TriggerTags.Contains("集中转移")));
            }
            else
            {
                Assert.AreEqual("FC_TEAM", record.TargetId, $"模式 {mode} 槽 {holderSlot} 不应覆盖槽 {teammateSlot} 队友");
                Assert.IsFalse(record.TriggerTags.Contains("集中转移"));
                Assert.AreEqual(500 - enemyDamage, teammate.CurrentHp, "未覆盖队友自行承受伤害");
                Assert.AreEqual(500, holder.CurrentHp, "持有者在覆盖范围外不得承伤");
            }
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide teamSide,
            int slotIndex,
            int maxHp = 500,
            int atk = 100,
            int def = 0,
            int spd = 10,
            CharacterProfile profile = null,
            int? maxUltimatePoints = null)
        {
            return new CharacterBase(
                roleType: RoleType.DPS,
                teamSide: teamSide,
                slotIndex: slotIndex,
                randomSource: null,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile ?? CreateProfile(),
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static CharacterProfile CreateProfile(
            string basicAttackDescription = "对目标造成一次测试伤害。",
            string ultimateDescription = "对目标造成一次测试终结伤害。",
            ElementType element = ElementType.None,
            double basicAttackMultiplier = 1.0,
            double ultimateMultiplier = 1.0)
        {
            return new CharacterProfile(
                displayName: "T23测试角色",
                title: "测试",
                basicAttackName: "测试普攻",
                basicAttackDescription: basicAttackDescription,
                ultimateName: "测试大招",
                ultimateDescription: ultimateDescription,
                passivePersistentLayer: string.Empty,
                element: element,
                basicAttackMultiplier: basicAttackMultiplier,
                ultimateMultiplier: ultimateMultiplier);
        }

        private static BattlePipeline CreatePipeline(
            int seed = 20261225,
            IEffectResolver effectResolver = null,
            bool enableAutoUltimate = false)
        {
            return new BattlePipeline(
                config: null,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: effectResolver,
                randomSource: new SeededRandomSource(seed),
                ultimateHook: null,
                enableAutoUltimate: enableAutoUltimate);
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
    }
}
