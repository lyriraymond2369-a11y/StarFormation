using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Relic;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T58 遗物纯词条规范与防回归硬性校验验收测试：
    /// 1) 全部 25 份磁盘遗物 JSON 与 RelicCatalog.CreateDefault() 100% 走 schemaVersion: 2 + 标准词条 triggerEffects[]，零裸 passiveStatBonus、零括号外裸数值；
    /// 2) RelicDatabaseJsonLoader 对括号外裸数值（攻击+N/防御+N/生命+N/速度+N/减伤+N/破防+N/ATK+N 等）、非零 passiveStatBonus 与禁用符号 U+25B6 硬性拦截；
    /// 3) 新增标准词条 【速度提升-X】(kw_spd_up) 在目录/磁盘/审计器/解析器/先手判定闭环生效；
    /// 4) 全部迁入标准词条的 1★/2★ 遗物在 BattlePipeline 中真实结算（攻/防/破防/速/生命/增伤/护盾/固伤降低等）；
    /// 5) UI 左侧 > 遗物 格式化输出全部走【词条-数值】且零裸文案、零 U+25B6，硬约束全绿。
    /// </summary>
    [TestFixture]
    public sealed class T58RelicKeywordOnlyEnforcementTests
    {
        private static string RelicsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Relics");
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");

        [TearDown]
        public void TearDown()
        {
            RelicCatalog.ResetDefault();
            KeywordCatalog.ResetDefault();
        }

        // ==================================================================
        // 1. 全部 25 份生产遗物 100% 走标准词条、零裸属性、零告警
        // ==================================================================

        [Test]
        public void T58_01_All25ProductionRelics_KeywordOnly_ZeroRawStatText_ZeroPassiveBonus()
        {
            RelicCatalog diskCatalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> relicWarnings);
            KeywordCatalog keywordCatalog = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> keywordWarnings);
            RelicCatalog builtInCatalog = RelicCatalog.CreateDefault();

            Assert.AreEqual(0, relicWarnings.Count, "All 25 relic JSONs must load with zero warnings.");
            Assert.AreEqual(0, keywordWarnings.Count, "All 69 keyword JSONs must load with zero warnings.");
            Assert.AreEqual(25, diskCatalog.Count);
            Assert.AreEqual(25, builtInCatalog.Count);
            Assert.AreEqual(69, keywordCatalog.Count);

            string[] files = Directory.GetFiles(RelicsDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Assert.AreEqual(25, files.Length);

            for (int i = 0; i < files.Length; i++)
            {
                string raw = File.ReadAllText(files[i]);
                StringAssert.Contains("\"schemaVersion\": 2", raw, $"Production relic must use schemaVersion 2: {files[i]}");
                StringAssert.DoesNotContain("\"passiveStatBonus\"", raw, $"Production relic must not declare passiveStatBonus: {files[i]}");
                StringAssert.DoesNotContain("\u25B6", raw, $"Forbidden U+25B6 found in {files[i]}");
            }

            var parser = new KeywordTextParser(keywordCatalog);
            int threeStarCount = 0;

            for (int i = 0; i < diskCatalog.All.Count; i++)
            {
                RelicDefinition disk = diskCatalog.All[i];
                Assert.IsTrue(builtInCatalog.TryGetById(disk.RelicId, out RelicDefinition builtIn), $"Missing built-in relic '{disk.RelicId}'.");

                Assert.DoesNotThrow(() => RelicDatabaseJsonLoader.ValidateKeywordOnlyContract(disk, disk.RelicId));
                Assert.DoesNotThrow(() => RelicDatabaseJsonLoader.ValidateKeywordOnlyContract(builtIn, builtIn.RelicId));

                Assert.IsFalse(
                    RelicDatabaseJsonLoader.HasNonZeroPassiveStatBonus(disk.PassiveStatBonus),
                    $"Disk relic '{disk.RelicId}' must have zero PassiveStatBonus.");
                Assert.IsFalse(
                    RelicDatabaseJsonLoader.HasNonZeroPassiveStatBonus(builtIn.PassiveStatBonus),
                    $"Built-in relic '{builtIn.RelicId}' must have zero PassiveStatBonus.");

                Assert.AreEqual(0, RelicDatabaseJsonLoader.FindRawStatBoostPhrases(disk.Description).Count, $"Raw stat text in {disk.RelicId}.description: {disk.Description}");
                Assert.AreEqual(0, RelicDatabaseJsonLoader.FindRawStatBoostPhrases(disk.EffectTag).Count, $"Raw stat text in {disk.RelicId}.effectTag: {disk.EffectTag}");
                Assert.Greater(disk.TriggerEffects.Count, 0, $"Relic '{disk.RelicId}' must define >= 1 triggerEffect.");

                Assert.AreEqual(builtIn.Description, disk.Description, $"Description mismatch on {disk.RelicId}");
                Assert.AreEqual(builtIn.EffectTag, disk.EffectTag, $"EffectTag mismatch on {disk.RelicId}");
                Assert.AreEqual(builtIn.SpecialMechanismTag, disk.SpecialMechanismTag, $"SpecialMechanismTag mismatch on {disk.RelicId}");
                Assert.AreEqual(builtIn.TriggerEffects.Count, disk.TriggerEffects.Count, $"TriggerEffects count mismatch on {disk.RelicId}");

                string allowedSpecialInner = null;
                if (disk.Rarity == RarityTier.ThreeStar)
                {
                    threeStarCount++;
                    Assert.IsFalse(string.IsNullOrWhiteSpace(disk.SpecialMechanismTag), $"3-star relic '{disk.RelicId}' must preserve specialMechanismTag.");
                    Assert.AreEqual(disk.SpecialMechanismTag, disk.EffectTag, $"3-star relic '{disk.RelicId}' effectTag should mirror specialMechanismTag.");
                    allowedSpecialInner = ExtractInnerBracket(disk.SpecialMechanismTag);
                }
                else
                {
                    // 1★ 与 2★ 遗物的 effectTag 必须是纯标准 【词条名-数值】 令牌
                    Assert.IsTrue(
                        disk.EffectTag.StartsWith("【", StringComparison.Ordinal) && disk.EffectTag.EndsWith("】", StringComparison.Ordinal),
                        $"1★/2★ relic '{disk.RelicId}' effectTag must be a pure 【词条名-数值】 token, got '{disk.EffectTag}'.");
                    Assert.IsTrue(
                        parser.TryParseSingleToken(disk.EffectTag, out KeywordTextToken tagToken) && tagToken.IsKeyword,
                        $"1★/2★ relic '{disk.RelicId}' effectTag '{disk.EffectTag}' must resolve to a registered keyword.");
                    Assert.IsTrue(
                        tagToken.NumericValue.HasValue && tagToken.NumericValue.Value > 0,
                        $"1★/2★ relic '{disk.RelicId}' effectTag '{disk.EffectTag}' must include positive numeric parameter.");
                }

                AssertAllBracketTokensRegistered(parser, disk.Description, allowedSpecialInner, $"{disk.RelicId}.description");
                AssertAllBracketTokensRegistered(parser, disk.EffectTag, allowedSpecialInner, $"{disk.RelicId}.effectTag");

                for (int j = 0; j < disk.TriggerEffects.Count; j++)
                {
                    RelicEffectEntry fx = disk.TriggerEffects[j];
                    if (!string.IsNullOrWhiteSpace(fx.KeywordToken))
                    {
                        AssertAllBracketTokensRegistered(parser, fx.KeywordToken, null, $"{disk.RelicId}.{fx.EffectId}.keywordToken");
                    }
                }
            }

            Assert.AreEqual(4, threeStarCount, "All 4 three-star special mechanism relics must be preserved.");
        }

        // ==================================================================
        // 2. RelicDatabaseJsonLoader 防回归硬拦截：裸数值、非零 passiveStatBonus、U+25B6
        // ==================================================================

        [Test]
        public void T58_02_RelicDatabaseJsonLoader_HardRejectsRawStatBoostPhrases_NonZeroPassiveStatBonus_AndForbiddenTriangle()
        {
            string[] forbiddenRawDescriptions =
            {
                "全队攻击 +3。",
                "全队攻击力+6。",
                "全队防御 +3。",
                "全队最大生命 +25。",
                "全队最大生命 +5%。",
                "全队速度 +2。",
                "全队固定减伤 +2。",
                "全队破防 +4。",
                "全队 ATK +5。",
                "开战时为全队展开 25% 最大生命护盾。",
                "全队提升攻击 6 点。"
            };

            for (int i = 0; i < forbiddenRawDescriptions.Length; i++)
            {
                string badDesc = forbiddenRawDescriptions[i];
                IReadOnlyList<string> detected = RelicDatabaseJsonLoader.FindRawStatBoostPhrases(badDesc);
                Assert.Greater(detected.Count, 0, $"FindRawStatBoostPhrases must catch raw stat phrase: {badDesc}");

                string badJson = $@"{{
                    ""schemaVersion"": 2,
                    ""relicId"": ""relic_bad_desc_{i}"",
                    ""displayName"": ""违规描述遗物"",
                    ""star"": 1,
                    ""description"": ""{badDesc}"",
                    ""effectTag"": ""【攻击提升-3】""
                }}";

                RelicDataValidationException ex = Assert.Throws<RelicDataValidationException>(() =>
                    RelicDatabaseJsonLoader.ParseRelicDefinition(badJson, $"bad_desc_{i}.json"));
                Assert.AreEqual("description", ex.FieldPath);
            }

            string[] forbiddenRawEffectTags =
            {
                "攻击 +3",
                "防御 +3",
                "生命 +5%",
                "生命 +25",
                "速度 +2",
                "减伤 +2",
                "破防 +4",
                "ATK+3"
            };

            for (int i = 0; i < forbiddenRawEffectTags.Length; i++)
            {
                string badTag = forbiddenRawEffectTags[i];
                string badJson = $@"{{
                    ""schemaVersion"": 2,
                    ""relicId"": ""relic_bad_tag_{i}"",
                    ""displayName"": ""违规标签遗物"",
                    ""star"": 1,
                    ""description"": ""开战时全队获得【攻击提升-3】。"",
                    ""effectTag"": ""{badTag}""
                }}";

                RelicDataValidationException ex = Assert.Throws<RelicDataValidationException>(() =>
                    RelicDatabaseJsonLoader.ParseRelicDefinition(badJson, $"bad_tag_{i}.json"));
                Assert.AreEqual("effectTag", ex.FieldPath);
            }

            const string badPassiveJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_bad_passive"",
                ""displayName"": ""违规裸属性遗物"",
                ""star"": 1,
                ""description"": ""开战时全队获得【攻击提升-3】。"",
                ""effectTag"": ""【攻击提升-3】"",
                ""passiveStatBonus"": {
                    ""attackFlat"": 3
                }
            }";

            RelicDataValidationException passiveEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(badPassiveJson, "bad_passive.json"));
            Assert.AreEqual("passiveStatBonus", passiveEx.FieldPath);

            // 禁用符号 U+25B6 仍保持严格拦截
            string forbiddenTriangleJson = @"{
                ""schemaVersion"": 2,
                ""relicId"": ""relic_bad_glyph"",
                ""displayName"": ""禁字符遗物"",
                ""star"": 1,
                ""description"": ""开战 " + "\u25B6" + @" 获得【攻击提升-3】。"",
                ""effectTag"": ""【攻击提升-3】""
            }";
            RelicDataValidationException glyphEx = Assert.Throws<RelicDataValidationException>(() =>
                RelicDatabaseJsonLoader.ParseRelicDefinition(forbiddenTriangleJson, "bad_glyph.json"));
            Assert.AreEqual("description", glyphEx.FieldPath);

            // 合法标准词条与 3★ 特殊机制反噬描述不误报
            string[] validDescriptions =
            {
                "开战时全队获得【攻击提升-3】。",
                "开战时全队获得【防御提升-4】与【护盾-15】。",
                "开战时全队获得【速度提升-4】；第 1 个大回合开始时全队获得【受伤降低-10】。",
                "【时间赊欠】前 2 个大回合开始时，全队获得【点数获取-1】与【伤害提升-18】；第 3 个大回合开始时，全队承受 12% 最大生命的无视护盾反噬并触发【点数降低-1】。",
                "【异常增殖】每当触发元素反应后（每回合最多 2 次），对受击者十字相邻敌方造成 8% 最大生命伤害，并使全队获得【战役激增-6】；代价是开战时我方全体承受【受伤提升-10】。"
            };
            for (int i = 0; i < validDescriptions.Length; i++)
            {
                Assert.AreEqual(0, RelicDatabaseJsonLoader.FindRawStatBoostPhrases(validDescriptions[i]).Count, $"Unexpected false positive on: {validDescriptions[i]}");
            }
        }

        // ==================================================================
        // 3. 【速度提升-X】(kw_spd_up) 词条闭环与先手阵营刷新
        // ==================================================================

        [Test]
        public void T58_03_SpeedUpKeyword_RegisteredAndFlipsFirstMoverInBattlePipeline()
        {
            KeywordCatalog builtIn = KeywordCatalog.CreateDefault();
            KeywordCatalog disk = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(KeywordsDirectory, out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(69, builtIn.Count);
            Assert.AreEqual(69, disk.Count);

            Assert.AreEqual("kw_spd_up", KeywordEffectIds.SpeedUp);
            Assert.IsTrue(builtIn.TryGetById("kw_spd_up", out KeywordDefinition def));
            Assert.IsTrue(disk.TryGetById("kw_spd_up", out KeywordDefinition diskDef));
            Assert.AreEqual("速度提升", def.DisplayName);
            Assert.AreEqual(def.DisplayName, diskDef.DisplayName);
            Assert.AreEqual(KeywordCategory.Support, def.Category);
            Assert.IsTrue(def.IsStackable);
            Assert.AreEqual("速度提升 4 点", def.FormatDescription(4));
            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword(KeywordEffectIds.SpeedUp));

            // 持有 relic_drift_chronometer（开战【速度提升-4】）使我方速度 10 -> 14 反超敌方 12，刷新先手阵营为 Player
            RelicCatalog relicCatalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            Assert.IsTrue(relicCatalog.TryGetById("relic_drift_chronometer", out RelicDefinition chronometer));

            CharacterBase ally = CreateUnit("p_spd", TeamSide.Player, slotIndex: 1, maxHp: 120, attack: 20, defense: 5, speed: 10);
            CharacterBase enemy = CreateUnit("e_spd", TeamSide.Enemy, slotIndex: 1, maxHp: 120, attack: 20, defense: 5, speed: 12);

            var pipeline = new BattlePipeline(GameConfig.Default);
            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { chronometer });

            Assert.AreEqual(14, ally.Speed, "relic_drift_chronometer should apply 【速度提升-4】 at battle start.");
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover, "Speed boost at OnBattleStart must refresh FirstMover.");
        }

        // ==================================================================
        // 4. 全部迁移遗物在 BattlePipeline 中的真实运行时结算（含【固伤降低-2】实际减伤）
        // ==================================================================

        [Test]
        public void T58_04_MigratedRelics_ApplyRealRuntimeEffectsInBattlePipeline()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);

            // 校准小齿轮：【攻击提升-3】
            RunSingleRelicInit(catalog, "relic_brass_pinion", (ally, enemy) =>
            {
                Assert.AreEqual(28, ally.Attack);
                Assert.AreEqual(20, enemy.Attack);
            });

            // 星舰蒙皮片：【防御提升-3】
            RunSingleRelicInit(catalog, "relic_alloy_plate", (ally, enemy) =>
            {
                Assert.AreEqual(8, ally.Defense);
                Assert.AreEqual(10, enemy.Defense);
            });

            // 低阻轴承环：【速度提升-2】
            RunSingleRelicInit(catalog, "relic_bearing_ring", (ally, enemy) =>
            {
                Assert.AreEqual(14, ally.Speed);
                Assert.AreEqual(10, enemy.Speed);
            });

            // 舱壁支撑栓：【生命提升-5】
            RunSingleRelicInit(catalog, "relic_bulkhead_brace", (ally, enemy) =>
            {
                Assert.AreEqual(210, ally.MaxHp);
                Assert.AreEqual(210, ally.CurrentHp);
            });

            // 备燃保险丝：【伤害提升-5】
            RunSingleRelicInit(catalog, "relic_capacitor_fuse", (ally, enemy) =>
            {
                Assert.AreEqual(0.05, ally.DamageUpRate, 1e-9);
            });

            // 微型冷却管：【护盾-25】
            RunSingleRelicInit(catalog, "relic_coolant_cell", (ally, enemy) =>
            {
                Assert.AreEqual(25, ally.CurrentShield);
            });

            // 碎光准星：【防御降低-4】（施加于敌方全体）
            RunSingleRelicInit(catalog, "relic_focus_shard", (ally, enemy) =>
            {
                Assert.AreEqual(5, ally.Defense);
                Assert.AreEqual(6, enemy.Defense);
            });

            // 星轨罗盘：【攻击提升-4】+【速度提升-2】
            RunSingleRelicInit(catalog, "relic_star_compass", (ally, enemy) =>
            {
                Assert.AreEqual(29, ally.Attack);
                Assert.AreEqual(14, ally.Speed);
            });

            // 棱光护符：【防御提升-4】+【护盾-15】
            RunSingleRelicInit(catalog, "relic_aegis_prism", (ally, enemy) =>
            {
                Assert.AreEqual(9, ally.Defense);
                Assert.AreEqual(15, ally.CurrentShield);
            });

            // 耀星核心：【伤害提升-12】+【攻击提升-6】
            RunSingleRelicInit(catalog, "relic_solar_core", (ally, enemy) =>
            {
                Assert.AreEqual(0.12, ally.DamageUpRate, 1e-9);
                Assert.AreEqual(31, ally.Attack);
            });

            // 铁穹之心：【受伤降低-12】+【防御提升-5】
            RunSingleRelicInit(catalog, "relic_bastion_heart", (ally, enemy) =>
            {
                Assert.AreEqual(0.12, ally.DamageTakenDownRate, 1e-9);
                Assert.AreEqual(10, ally.Defense);
            });

            // 裂星目镜：【暴击提升-15】+【暴伤提升-20】+【攻击提升-3】
            RunSingleRelicInit(catalog, "relic_shatter_lens", (ally, enemy) =>
            {
                Assert.AreEqual(0.15, ally.CritRate, 1e-9);
                Assert.AreEqual(0.20, ally.CritDamageBonus, 1e-9);
                Assert.AreEqual(28, ally.Attack);
            });

            // 星穹虹吸器：【点数获取-1】+【生命提升-12】
            RunSingleRelicInit(catalog, "relic_astral_siphon", (ally, enemy) =>
            {
                Assert.AreEqual(1, ally.CurrentUltimatePoints);
                Assert.AreEqual(224, ally.MaxHp);
            });

            // 星盘·碎片：【伤害提升-8】+【攻击提升-4】+【生命提升-10】
            RunSingleRelicInit(catalog, "relic_astrolabe_shard", (ally, enemy) =>
            {
                Assert.AreEqual(0.08, ally.DamageUpRate, 1e-9);
                Assert.AreEqual(29, ally.Attack);
                Assert.AreEqual(220, ally.MaxHp);
            });

            // 渡星暗印：【暴击提升-10】+【攻击提升-3】+【速度提升-2】
            RunSingleRelicInit(catalog, "relic_merchant_seal", (ally, enemy) =>
            {
                Assert.AreEqual(0.10, ally.CritRate, 1e-9);
                Assert.AreEqual(28, ally.Attack);
                Assert.AreEqual(14, ally.Speed);
            });

            // 阻尼衬板：【固伤降低-2】在真实战斗回合中使敌方攻击伤害精确减少 2 点
            Assert.IsTrue(catalog.TryGetById("relic_baffle_sheet", out RelicDefinition baffle));
            CharacterBase defender = CreateUnit("p_baffle", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 10, defense: 5, speed: 5);
            CharacterBase attacker = CreateUnit("e_baffle", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 25, defense: 0, speed: 20);
            var battle = new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(58));
            battle.Initialize(
                new ICharacterBase[] { defender },
                new ICharacterBase[] { attacker },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { baffle });

            Assert.AreEqual(2, defender.FlatDamageDownAmount, "relic_baffle_sheet should apply 【固伤降低-2】.");
            battle.StepRound();
            // 敌方攻击 25 - 我方防御 5 = 20 基础伤害，经【固伤降低-2】变为 18 伤害 -> 200 - 18 = 182
            Assert.AreEqual(182, defender.CurrentHp, "【固伤降低-2】 must reduce incoming combat damage by 2 (20 -> 18).");
        }

        // ==================================================================
        // 5. UI 展示格式化零裸文案与项目硬约束复核
        // ==================================================================

        [Test]
        public void T58_05_UiRelicBarFormatting_All25RelicsUseStandardKeywords_AndHardConstraintsHold()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            string formatted = MainBattleView.FormatPlayerRelicText(catalog.All);

            StringAssert.Contains("> 遗物（25）：", formatted);
            StringAssert.Contains("校准小齿轮 [1星] 【攻击提升-3】", formatted);
            StringAssert.Contains("星舰蒙皮片 [1星] 【防御提升-3】", formatted);
            StringAssert.Contains("阻尼衬板 [1星] 【固伤降低-2】", formatted);
            StringAssert.Contains("低阻轴承环 [1星] 【速度提升-2】", formatted);
            StringAssert.Contains("舱壁支撑栓 [1星] 【生命提升-5】", formatted);
            StringAssert.Contains("备燃保险丝 [1星] 【伤害提升-5】", formatted);
            StringAssert.Contains("微型冷却管 [1星] 【护盾-25】", formatted);
            StringAssert.Contains("碎光准星 [1星] 【防御降低-4】", formatted);
            StringAssert.Contains("【时间赊欠】", formatted);
            StringAssert.Contains("【异常增殖】", formatted);
            StringAssert.Contains("【逆时校盾】", formatted);
            StringAssert.Contains("【基准同频】", formatted);

            IReadOnlyList<string> rawInUi = RelicDatabaseJsonLoader.FindRawStatBoostPhrases(formatted);
            Assert.AreEqual(0, rawInUi.Count, $"UI relic bar must not contain raw stat boost text: {string.Join(", ", rawInUi)}");
            StringAssert.DoesNotContain("\u25B6", formatted);

            // 硬约束核验
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            string uiAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "UI", "StarGrid.UI.asmdef");
            StringAssert.Contains("\"noEngineReferences\": true", File.ReadAllText(coreAsmdefPath));
            StringAssert.DoesNotContain("Unity.InputSystem", File.ReadAllText(uiAsmdefPath));

            string[] pureCoreFiles =
            {
                Path.Combine(Application.dataPath, "Scripts", "CharacterBase", "ICharacterBase.cs"),
                Path.Combine(Application.dataPath, "Scripts", "CharacterBase", "CharacterBase.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Combat", "BattlePipeline.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Combat", "CombatEffectExecutor.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Effects", "EffectDefinition.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Effects", "EffectResolver.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Keywords", "KeywordCatalog.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Keywords", "CharacterKeywordAuditor.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicCatalog.cs"),
                Path.Combine(Application.dataPath, "Scripts", "Core", "Relic", "RelicDatabaseJsonLoader.cs")
            };

            for (int i = 0; i < pureCoreFiles.Length; i++)
            {
                string source = File.ReadAllText(pureCoreFiles[i]);
                StringAssert.DoesNotContain("using UnityEngine", source, pureCoreFiles[i]);
                StringAssert.DoesNotContain("using UnityEditor", source, pureCoreFiles[i]);
                StringAssert.DoesNotContain("\u25B6", source, pureCoreFiles[i]);
            }
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private static void RunSingleRelicInit(
            RelicCatalog catalog,
            string relicId,
            Action<CharacterBase, CharacterBase> assertAction)
        {
            Assert.IsTrue(catalog.TryGetById(relicId, out RelicDefinition relic), $"Missing relic '{relicId}'.");
            CharacterBase ally = CreateUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 25, defense: 5, speed: 12);
            CharacterBase enemy = CreateUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 20, defense: 10, speed: 10);

            var pipeline = new BattlePipeline(GameConfig.Default);
            pipeline.Initialize(
                new ICharacterBase[] { ally },
                new ICharacterBase[] { enemy },
                clearResidualElementalStatuses: true,
                ownedRelics: new[] { relic });

            assertAction(ally, enemy);
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide side,
            int slotIndex,
            int maxHp,
            int attack,
            int defense,
            int speed)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slotIndex,
                instanceId: instanceId,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                critDamageBonus: 0.0);
        }

        private static string ExtractInnerBracket(string rawTag)
        {
            if (string.IsNullOrWhiteSpace(rawTag))
            {
                return null;
            }

            string trimmed = rawTag.Trim();
            return trimmed.Length >= 2 && trimmed[0] == '【' && trimmed[trimmed.Length - 1] == '】'
                ? trimmed.Substring(1, trimmed.Length - 2)
                : trimmed;
        }

        private static void AssertAllBracketTokensRegistered(
            KeywordTextParser parser,
            string text,
            string allowedSpecialMechanismInner,
            string context)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int idx = 0;
            while (idx < text.Length)
            {
                int open = text.IndexOf('【', idx);
                if (open < 0)
                {
                    break;
                }

                int close = text.IndexOf('】', open + 1);
                if (close < 0)
                {
                    break;
                }

                string token = text.Substring(open, close - open + 1);
                string inner = text.Substring(open + 1, close - open - 1);
                idx = close + 1;

                if (!string.IsNullOrEmpty(allowedSpecialMechanismInner)
                    && StringComparer.Ordinal.Equals(inner, allowedSpecialMechanismInner))
                {
                    continue;
                }

                Assert.IsTrue(
                    parser.TryParseSingleToken(token, out KeywordTextToken parsed) && parsed.IsKeyword,
                    $"Unregistered bracket token '{token}' found in {context}: {text}");
            }
        }
    }
}
