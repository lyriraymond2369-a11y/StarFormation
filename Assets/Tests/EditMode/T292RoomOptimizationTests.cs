using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T292RoomOptimizationTests
    {
        private static readonly string SampleRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        // ==================================================================
        // 1. CombatTriggerTimingHelper 与 CharacterEffectEntryDto.TriggerTiming
        // ==================================================================

        [Test]
        public void CombatTriggerTiming_AllEnumNamesAndDisplayNames_ParseAndFormatCleanly()
        {
            Array values = Enum.GetValues(typeof(CombatTriggerTiming));
            Assert.AreEqual(17, values.Length, "Expected 17 CombatTriggerTiming values (None..Custom).");

            foreach (CombatTriggerTiming timing in values)
            {
                string rawUpper = timing.ToString().ToUpperInvariant();
                CombatTriggerTiming parsed = CombatTriggerTimingHelper.ParseOrCustom(rawUpper, out string warning);
                Assert.AreEqual(timing, parsed, $"Case-insensitive parse failed for {timing}.");
                Assert.IsNull(warning, $"Standard enum name '{timing}' should not produce a warning.");

                string displayName = CombatTriggerTimingHelper.GetDisplayName(timing);
                Assert.IsFalse(string.IsNullOrWhiteSpace(displayName), $"DisplayName missing for {timing}.");
                Assert.AreNotEqual("未知触发器", displayName, $"Unexpected fallback displayName for {timing}.");
            }

            Assert.AreEqual("完整大回合前", CombatTriggerTimingHelper.GetDisplayName(CombatTriggerTiming.OnFullRoundStart));
            Assert.AreEqual("受击前", CombatTriggerTimingHelper.GetDisplayName(CombatTriggerTiming.OnBeforeDamaged));
            Assert.AreEqual("受击后", CombatTriggerTimingHelper.GetDisplayName(CombatTriggerTiming.OnAfterDamaged));
            Assert.AreEqual("出手前", CombatTriggerTimingHelper.GetDisplayName(CombatTriggerTiming.OnBeforeAction));
            Assert.AreEqual("出手后", CombatTriggerTimingHelper.GetDisplayName(CombatTriggerTiming.OnAfterAction));
        }

        [Test]
        public void CombatTriggerTiming_LegacyAliasesAndUnknownValues_BehaveDefensively()
        {
            Assert.AreEqual(
                CombatTriggerTiming.OnFullRoundStart,
                CombatTriggerTimingHelper.ParseOrCustom("OnRoundStart", out string warn1));
            Assert.IsNull(warn1);

            Assert.AreEqual(
                CombatTriggerTiming.OnAfterDamaged,
                CombatTriggerTimingHelper.ParseOrCustom("onDamaged", out string warn2));
            Assert.IsNull(warn2);

            Assert.AreEqual(
                CombatTriggerTiming.OnFullRoundEnd,
                CombatTriggerTimingHelper.ParseOrCustom("OnRoundEnd", out string warn3));
            Assert.IsNull(warn3);

            CombatTriggerTiming unknown = CombatTriggerTimingHelper.ParseOrCustom("OnFutureStarEclipse", out string unknownWarn);
            Assert.AreEqual(CombatTriggerTiming.Custom, unknown);
            Assert.IsFalse(string.IsNullOrWhiteSpace(unknownWarn));
            StringAssert.Contains("OnFutureStarEclipse", unknownWarn);

            // 纯数字不误解析为合法枚举
            CombatTriggerTiming numeric = CombatTriggerTimingHelper.ParseOrCustom("99", out string numericWarn);
            Assert.AreEqual(CombatTriggerTiming.Custom, numeric);
            Assert.IsFalse(string.IsNullOrWhiteSpace(numericWarn));

            // CharacterEffectEntryDto 只读计算属性验证
            var dtoLegacy = new CharacterEffectEntryDto("OnRoundStart", "Self", "ApplySpiritShield", value: 15);
            Assert.AreEqual("OnRoundStart", dtoLegacy.Trigger);
            Assert.AreEqual(CombatTriggerTiming.OnFullRoundStart, dtoLegacy.TriggerTiming);

            var dtoUnknown = new CharacterEffectEntryDto("OnFutureMechanic", "Self", "CustomEffect");
            Assert.AreEqual(CombatTriggerTiming.Custom, dtoUnknown.TriggerTiming);
        }

        // ==================================================================
        // 2. 对话树解析、汇聚、断链、死循环与向后兼容
        // ==================================================================

        [Test]
        public void DialogueTree_ConvergingBranchesAndDialogueOnlyEvent_ParseSuccessfully()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_TREE_ONLY"",
                ""displayName"": ""纯对话树事件"",
                ""nodeType"": ""Event"",
                ""layerMin"": 1,
                ""layerMax"": 2,
                ""weight"": 100,
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""speakerName"": ""领航员"",
                                ""portraitKey"": ""PORTRAIT_NAV"",
                                ""text"": ""前方出现两条航路。"",
                                ""choices"": [
                                    {
                                        ""choiceId"": ""left"",
                                        ""label"": ""左航道"",
                                        ""nextNodeId"": ""n_converge"",
                                        ""outcomes"": [ { ""kind"": ""ModifyCurrency"", ""value"": 10 } ]
                                    },
                                    {
                                        ""choiceId"": ""right"",
                                        ""label"": ""右航道"",
                                        ""nextNodeId"": ""n_converge""
                                    }
                                ]
                            },
                            {
                                ""nodeId"": ""n_converge"",
                                ""text"": ""两条航路最终汇聚于星门。""
                            }
                        ]
                    }
                }
            }";

            RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinition(json, "tree_only.json");
            Assert.IsNotNull(room.EventPayload);
            Assert.IsTrue(room.EventPayload.HasDialogueTree);
            Assert.AreEqual(string.Empty, room.EventPayload.BodyText);
            Assert.AreEqual(0, room.EventPayload.Choices.Count);

            DialogueTreeDefinition tree = room.EventPayload.DialogueTree;
            Assert.AreEqual("n1", tree.StartNodeId);
            Assert.IsTrue(tree.TryGetNode("n1", out DialogueNodeDefinition n1));
            Assert.IsFalse(n1.IsEnd);
            Assert.AreEqual(2, n1.Choices.Count);

            Assert.IsTrue(tree.TryGetNode("n_converge", out DialogueNodeDefinition nConverge));
            Assert.IsTrue(nConverge.IsEnd);
        }

        [Test]
        public void DialogueTree_DanglingNextNodeId_ThrowsValidationException()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_DANGLING"",
                ""displayName"": ""断链对话树"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""text"": ""指向不存在的节点"",
                                ""nextNodeId"": ""n_missing""
                            }
                        ]
                    }
                }
            }";

            RoomDataValidationException ex = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(json, "dangling.json"));
            StringAssert.Contains("n_missing", ex.Message);
        }

        [Test]
        public void DialogueTree_DeadLoopWithNoExit_ThrowsValidationException()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_LOOP"",
                ""displayName"": ""死循环对话树"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""text"": ""节点 A"",
                                ""nextNodeId"": ""n2""
                            },
                            {
                                ""nodeId"": ""n2"",
                                ""text"": ""节点 B"",
                                ""nextNodeId"": ""n1""
                            }
                        ]
                    }
                }
            }";

            RoomDataValidationException ex = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(json, "loop.json"));
            StringAssert.Contains("dead loop", ex.Message);
        }

        [Test]
        public void LegacyEventAndRewardJson_WithoutDialogueTree_StillParseSuccessfully()
        {
            const string legacyEvent = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_LEGACY"",
                ""displayName"": ""旧版事件"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""bodyText"": ""旧版事件正文"",
                    ""choices"": [
                        {
                            ""choiceId"": ""c1"",
                            ""label"": ""继续"",
                            ""resultTexts"": [ ""完成。"" ]
                        }
                    ]
                }
            }";

            const string legacyReward = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_RWD_LEGACY"",
                ""displayName"": ""旧版奖励"",
                ""nodeType"": ""Reward"",
                ""reward"": {
                    ""buffChoiceCount"": 3,
                    ""relicChance"": 0.25,
                    ""currencyMin"": 10,
                    ""currencyMax"": 20,
                    ""allowSkip"": true
                }
            }";

            RoomDefinition evt = RoomDatabaseJsonLoader.ParseRoomDefinition(legacyEvent, "legacy_evt.json");
            Assert.IsFalse(evt.EventPayload.HasDialogueTree);
            Assert.AreEqual("旧版事件正文", evt.EventPayload.BodyText);
            Assert.AreEqual(1, evt.EventPayload.Choices.Count);

            RoomDefinition rwd = RoomDatabaseJsonLoader.ParseRoomDefinition(legacyReward, "legacy_rwd.json");
            Assert.IsFalse(rwd.RewardPayload.HasDialogueTree);
            Assert.AreEqual(3, rwd.RewardPayload.BuffChoiceCount);
        }

        // ==================================================================
        // 3. 战斗房间规则与防御性编程
        // ==================================================================

        [Test]
        public void CombatRoomRules_KnownAndUnknownFields_DefensivePassthroughWithWarnings()
        {
            const string json = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_BTL_RULES_TEST"",
                ""displayName"": ""规则防御测试房"",
                ""nodeType"": ""Battle"",
                ""layerMin"": 1,
                ""layerMax"": 2,
                ""weight"": 100,
                ""combat"": {
                    ""enemySlots"": [
                        { ""slotIndex"": 0, ""enemyUnitId"": ""S1_铁盾哨兵"" }
                    ],
                    ""rules"": [
                        {
                            ""ruleId"": ""R_KNOWN"",
                            ""displayName"": ""开局护盾"",
                            ""description"": ""开战时全体敌军获得护盾"",
                            ""trigger"": ""OnBattleStart"",
                            ""targetScope"": ""AllAliveEnemies"",
                            ""effectKind"": ""ApplyShield"",
                            ""value"": 25,
                            ""element"": ""Geo"",
                            ""keywords"": [ ""灵盾"" ],
                            ""isEnabled"": true
                        },
                        {
                            ""ruleId"": ""R_FUTURE"",
                            ""displayName"": ""未来扩展机制"",
                            ""trigger"": ""OnStarEclipsePhase"",
                            ""targetScope"": ""FutureCustomScope"",
                            ""effectKind"": ""SummonMeteorStorm"",
                            ""value"": 3,
                            ""keywords"": [ ""星蚀过载"" ],
                            ""isEnabled"": true,
                            ""extraParams"": {
                                ""meteorCount"": ""5""
                            },
                            ""futureInlineFlag"": true
                        }
                    ]
                }
            }";

            RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                json,
                out IReadOnlyList<string> warnings,
                "rules_test.json");

            Assert.AreEqual(2, room.CombatPayload.Rules.Count);

            CombatRoomRuleDefinition known = room.CombatPayload.Rules[0];
            Assert.AreEqual("R_KNOWN", known.RuleId);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, known.Trigger);
            Assert.AreEqual(RoomRuleEffectKind.ApplyShield, known.EffectKind);
            Assert.AreEqual(ElementType.Geo, known.Element);
            Assert.AreEqual(25.0, known.Value.Value, 1e-6);

            CombatRoomRuleDefinition future = room.CombatPayload.Rules[1];
            Assert.AreEqual(CombatTriggerTiming.Custom, future.Trigger);
            Assert.AreEqual("OnStarEclipsePhase", future.RawTrigger);
            Assert.AreEqual("FutureCustomScope", future.TargetScope);
            Assert.AreEqual(RoomRuleEffectKind.Custom, future.EffectKind);
            Assert.AreEqual("SummonMeteorStorm", future.RawEffectKind);
            Assert.AreEqual(1, future.Keywords.Count);
            Assert.AreEqual("星蚀过载", future.Keywords[0]);
            Assert.AreEqual("5", future.ExtraParams["meteorCount"]);
            Assert.AreEqual("true", future.ExtraParams["futureInlineFlag"]);

            Assert.IsTrue(warnings.Any(w => w.Contains("OnStarEclipsePhase")), "Expected warning for unknown trigger.");
            Assert.IsTrue(warnings.Any(w => w.Contains("SummonMeteorStorm")), "Expected warning for unknown effectKind.");
            Assert.IsTrue(warnings.Any(w => w.Contains("星蚀过载")), "Expected warning for unknown keyword.");
            Assert.IsTrue(warnings.Any(w => w.Contains("meteorCount")), "Expected warning for extraParams key.");
            Assert.IsTrue(warnings.Any(w => w.Contains("futureInlineFlag")), "Expected warning for unknown top-level rule property.");
        }

        // ==================================================================
        // 4. 全部 7 份示例 JSON（含更新后的 Boss / Event / Reward / Shop / Rest）解析通过
        // ==================================================================

        [Test]
        public void AllFiveSampleJsons_ParseCleanlyWithUpdatedRulesAndDialogueTrees()
        {
            Assert.IsTrue(Directory.Exists(SampleRoomsDirectory), $"Directory not found: {SampleRoomsDirectory}");

            RoomLoadResult result = RoomDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                SampleRoomsDirectory,
                out IReadOnlyList<string> warnings,
                "*.json",
                recursive: true);

            Assert.GreaterOrEqual(result.Database.Count, 7);

            Assert.IsTrue(result.Database.TryGetRoom("ROOM_BOSS_S3_九重齿轮主脑", out RoomDefinition bossRoom));
            Assert.AreEqual(4, bossRoom.CombatPayload.Rules.Count);
            CombatRoomRuleDefinition openingRule = bossRoom.CombatPayload.Rules[0];
            Assert.AreEqual("RULE_OVERMIND_OPENING_FORTIFY", openingRule.RuleId);
            Assert.AreEqual(CombatTriggerTiming.OnBattleStart, openingRule.Trigger);
            Assert.AreEqual(RoomRuleEffectKind.GrantKeywords, openingRule.EffectKind);
            Assert.AreEqual(3, openingRule.Keywords.Count);

            CombatRoomRuleDefinition synergyRule = bossRoom.CombatPayload.Rules[1];
            Assert.AreEqual("RULE_OVERMIND_GEAR_SYNERGY", synergyRule.RuleId);
            Assert.AreEqual(CombatTriggerTiming.OnFullRoundStart, synergyRule.Trigger);
            Assert.IsTrue(synergyRule.ExtraParams.ContainsKey("scaleByAliveTargetCount"));

            Assert.IsTrue(result.Database.TryGetRoom("ROOM_EVT_星海残响", out RoomDefinition eventRoom));
            Assert.IsTrue(eventRoom.EventPayload.HasDialogueTree);
            Assert.AreEqual("node_intro", eventRoom.EventPayload.DialogueTree.StartNodeId);
            Assert.AreEqual(3, eventRoom.EventPayload.DialogueTree.Nodes.Count);
            Assert.AreEqual(2, eventRoom.EventPayload.Choices.Count);

            Assert.IsTrue(result.Database.TryGetRoom("ROOM_RWD_星尘补给舱", out RoomDefinition rewardRoom));
            Assert.IsTrue(rewardRoom.RewardPayload.HasDialogueTree);
            Assert.AreEqual("rwd_open", rewardRoom.RewardPayload.DialogueTree.StartNodeId);
            Assert.AreEqual(2, rewardRoom.RewardPayload.DialogueTree.Nodes.Count);

            // Boss 示例含 extraParams 扩展键，应产出非阻断告警而非抛异常，且不再含旧占位词“齿轮共鸣”
            Assert.IsTrue(result.HasWarnings);
            Assert.IsFalse(warnings.Any(w => w.Contains("齿轮共鸣")));
        }
    }
}
