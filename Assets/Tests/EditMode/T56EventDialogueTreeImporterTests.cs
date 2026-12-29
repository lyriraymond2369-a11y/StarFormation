using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using StarGrid.UI.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T56EventDialogueTreeImporterTests
    {
        private static readonly string EventRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms", "Event"));

        private static readonly string SamplePylonJsonPath =
            Path.Combine(EventRoomsDirectory, "ROOM_EVT_无声测距桩.json");

        private const string ForbiddenTriangle = "\u25B6";

        private static CharacterBase CreateTestUnit(
            string unitId,
            RoleType roleType = RoleType.Balanced,
            int maxHp = 200,
            int initialHp = 200)
        {
            var unit = new CharacterBase(
                roleType: roleType,
                teamSide: TeamSide.Player,
                slotIndex: 1,
                randomSource: new SeededRandomSource(5601),
                instanceId: unitId,
                maxHpOverride: maxHp,
                attackOverride: 40,
                defenseOverride: 10,
                speedOverride: 15);
            if (initialHp < maxHp)
            {
                unit.TakeDamage(maxHp - initialHp);
            }

            return unit;
        }

        // ==================================================================
        // 1. ROOM_EVT_无声测距桩.json 完整解析、目录批量校验与往返兼容
        // ==================================================================

        [Test]
        public void T56_01_SampleSilentRangePylon_ParsesCompletelyAndRoundTrips()
        {
            Assert.IsTrue(File.Exists(SamplePylonJsonPath), $"Sample Event JSON not found: {SamplePylonJsonPath}");
            string rawJson = File.ReadAllText(SamplePylonJsonPath);

            EventRoomImportResult importResult = RoomDatabaseJsonLoader.ImportEventRoom(
                rawJson,
                "ROOM_EVT_无声测距桩.json",
                RelicCatalog.Default);

            Assert.IsTrue(importResult.Success, $"Expected sample Event JSON to import cleanly: {importResult.Error}");
            Assert.AreEqual(0, importResult.Warnings.Count, "All 3 target relics exist in RelicCatalog.Default; expected 0 warnings.");

            RoomDefinition room = importResult.Room;
            Assert.AreEqual(1, room.SchemaVersion);
            Assert.AreEqual("ROOM_EVT_无声测距桩", room.RoomId);
            Assert.AreEqual("无声测距桩", room.DisplayName);
            Assert.AreEqual(MapNodeType.Event, room.NodeType);
            Assert.AreEqual("LORE_OUTPOST_PERIMETER", room.LoreTag);
            Assert.AreEqual("THREAD_BROKEN_SPINDLE", room.EventThreadId);
            Assert.AreEqual(0, room.ConditionTags.Count);

            Assert.IsNotNull(room.EventPayload);
            Assert.IsTrue(room.EventPayload.HasDialogueTree);
            Assert.AreEqual(string.Empty, room.EventPayload.BodyText, "Pure dialogueTree Event should allow omitting bodyText.");
            Assert.AreEqual(0, room.EventPayload.Choices.Count, "Pure dialogueTree Event should allow omitting legacy choices.");

            DialogueTreeDefinition tree = room.EventPayload.DialogueTree;
            Assert.AreEqual("pylon_intro", tree.StartNodeId);
            Assert.AreEqual(6, tree.Nodes.Count);
            Assert.IsTrue(tree.TryGetNode("pylon_intro", out DialogueNodeDefinition introNode));
            Assert.AreEqual("无声测距桩", introNode.SpeakerName);
            Assert.IsNull(introNode.PortraitKey);
            Assert.IsNull(introNode.NextNodeId);
            Assert.AreEqual(4, introNode.Choices.Count);

            Assert.IsTrue(tree.TryGetNode("pylon_res_calibrate", out DialogueNodeDefinition calibrateNode));
            Assert.AreEqual("寂灭_时空", calibrateNode.PortraitKey);
            Assert.AreEqual("pylon_epilogue", calibrateNode.NextNodeId);

            Assert.IsTrue(tree.TryGetNode("pylon_epilogue", out DialogueNodeDefinition epilogueNode));
            Assert.IsTrue(epilogueNode.IsEnd);

            // 验证三枚目标遗物与四类结算动作全部完整解析
            Assert.IsTrue(tree.TryGetChoice("choice_calibrate_focus", out DialogueChoiceNode c1));
            Assert.AreEqual("unit_in_party:寂灭_时空", c1.ConditionTags[0]);
            Assert.AreEqual(EventOutcomeKind.GrantRelic, c1.Outcomes[0].Kind);
            Assert.AreEqual("relic_focus_shard", c1.Outcomes[0].TargetId);
            Assert.AreEqual(EventOutcomeKind.ModifyCurrency, c1.Outcomes[1].Kind);
            Assert.AreEqual(15.0, c1.Outcomes[1].Value, 1e-6);

            Assert.IsTrue(tree.TryGetChoice("choice_pry_focus", out DialogueChoiceNode c2));
            Assert.AreEqual(EventOutcomeKind.DamagePercent, c2.Outcomes[1].Kind);
            Assert.AreEqual(0.1, c2.Outcomes[1].Value, 1e-6);

            Assert.IsTrue(tree.TryGetChoice("choice_exchange_baffle", out DialogueChoiceNode c3));
            Assert.AreEqual("currency_at_least:25", c3.ConditionTags[0]);
            Assert.AreEqual(EventOutcomeKind.ModifyCurrency, c3.Outcomes[0].Kind);
            Assert.AreEqual(-25.0, c3.Outcomes[0].Value, 1e-6);
            Assert.AreEqual(EventOutcomeKind.GrantRelic, c3.Outcomes[1].Kind);
            Assert.AreEqual("relic_baffle_sheet", c3.Outcomes[1].TargetId);
            Assert.AreEqual(EventOutcomeKind.HealPercent, c3.Outcomes[2].Kind);
            Assert.AreEqual(0.15, c3.Outcomes[2].Value, 1e-6);

            Assert.IsTrue(tree.TryGetChoice("choice_salvage_plate", out DialogueChoiceNode c4));
            Assert.AreEqual(EventOutcomeKind.GrantRelic, c4.Outcomes[0].Kind);
            Assert.AreEqual("relic_alloy_plate", c4.Outcomes[0].TargetId);

            // ToJson -> Parse 往返完全等价
            string serialized = RoomDatabaseJsonLoader.ToJson(room, indented: true);
            Assert.IsFalse(serialized.Contains(ForbiddenTriangle));
            RoomDefinition roundTripped = RoomDatabaseJsonLoader.ParseRoomDefinition(serialized, "roundtrip_pylon.json");
            Assert.AreEqual(room.RoomId, roundTripped.RoomId);
            Assert.AreEqual(room.LoreTag, roundTripped.LoreTag);
            Assert.AreEqual(room.EventThreadId, roundTripped.EventThreadId);
            Assert.AreEqual(tree.StartNodeId, roundTripped.EventPayload.DialogueTree.StartNodeId);
            Assert.AreEqual(tree.Nodes.Count, roundTripped.EventPayload.DialogueTree.Nodes.Count);
            Assert.AreEqual(4, roundTripped.EventPayload.DialogueTree.Nodes[0].Choices.Count);
        }

        // ==================================================================
        // 2. 最小可选字段缺省 Event dialogueTree JSON 读取与往返
        // ==================================================================

        [Test]
        public void T56_02_MinimalDialogueTreeEventJson_OptionalFieldsDefaultAndRoundTrip()
        {
            const string minimalJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_MINIMAL_TREE"",
                ""displayName"": ""最小测距样板"",
                ""nodeType"": ""Event"",
                ""loreTag"": ""LORE_MINIMAL"",
                ""eventThreadId"": ""THREAD_MINIMAL"",
                ""conditionTags"": [""thread_seen:THREAD_BROKEN_SPINDLE""],
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n_root"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n_root"",
                                ""speakerName"": ""终端"",
                                ""portraitKey"": null,
                                ""text"": ""发现未登记信号源。"",
                                ""nextNodeId"": null,
                                ""choices"": [
                                    {
                                        ""choiceId"": ""c_take"",
                                        ""label"": ""拾取残片"",
                                        ""conditionTags"": [],
                                        ""nextNodeId"": null,
                                        ""outcomes"": [
                                            { ""kind"": ""ModifyCurrency"", ""targetId"": null, ""value"": 20 }
                                        ]
                                    }
                                ]
                            }
                        ]
                    }
                }
            }";

            RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                minimalJson,
                out IReadOnlyList<string> warnings,
                "minimal_event.json",
                RelicCatalog.Default);

            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(1, room.LayerMin);
            Assert.AreEqual(1, room.LayerMax);
            Assert.AreEqual(100, room.Weight);
            Assert.IsNull(room.BgmKey);
            Assert.IsNull(room.IntroDialogue);
            Assert.AreEqual("LORE_MINIMAL", room.LoreTag);
            Assert.AreEqual("THREAD_MINIMAL", room.EventThreadId);
            Assert.AreEqual(1, room.ConditionTags.Count);
            Assert.AreEqual("thread_seen:THREAD_BROKEN_SPINDLE", room.ConditionTags[0]);

            string roundTripJson = RoomDatabaseJsonLoader.ToJson(room, indented: false);
            RoomDefinition reparsed = RoomDatabaseJsonLoader.ParseRoomDefinition(roundTripJson, "minimal_rt.json");
            Assert.AreEqual("ROOM_EVT_MINIMAL_TREE", reparsed.RoomId);
            Assert.AreEqual("n_root", reparsed.EventPayload.DialogueTree.StartNodeId);
            Assert.AreEqual(1, reparsed.ConditionTags.Count);
        }

        // ==================================================================
        // 3. startNodeId / node.nextNodeId / choice.nextNodeId 悬空引用拦截
        // ==================================================================

        [Test]
        public void T56_03_DanglingReferences_StartNodeIdAndNextNodeId_AreRejected()
        {
            const string missingStartNodeJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_BAD_START"",
                ""displayName"": ""悬空起点"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""node_does_not_exist"",
                        ""nodes"": [
                            { ""nodeId"": ""n1"", ""text"": ""正文"", ""nextNodeId"": null, ""choices"": [] }
                        ]
                    }
                }
            }";

            RoomDataValidationException startEx = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(missingStartNodeJson, "bad_start.json"));
            StringAssert.Contains("node_does_not_exist", startEx.Message);
            StringAssert.Contains("startNodeId", startEx.FieldPath);

            const string danglingNodeNextJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_BAD_NODE_NEXT"",
                ""displayName"": ""节点断链"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            { ""nodeId"": ""n1"", ""text"": ""正文"", ""nextNodeId"": ""n_ghost"", ""choices"": [] }
                        ]
                    }
                }
            }";

            RoomDataValidationException nodeNextEx = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(danglingNodeNextJson, "bad_node_next.json"));
            StringAssert.Contains("n_ghost", nodeNextEx.Message);
            StringAssert.Contains("nextNodeId", nodeNextEx.FieldPath);

            const string danglingChoiceNextJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_BAD_CHOICE_NEXT"",
                ""displayName"": ""选项断链"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""text"": ""请选择"",
                                ""choices"": [
                                    { ""choiceId"": ""c1"", ""label"": ""前往未知"", ""nextNodeId"": ""n_missing_branch"" }
                                ]
                            }
                        ]
                    }
                }
            }";

            RoomDataValidationException choiceNextEx = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(danglingChoiceNextJson, "bad_choice_next.json"));
            StringAssert.Contains("n_missing_branch", choiceNextEx.Message);
            StringAssert.Contains("choices[0].nextNodeId", choiceNextEx.FieldPath);
        }

        // ==================================================================
        // 4. 同一树内重复 nodeId 与跨节点重复 choiceId 拦截
        // ==================================================================

        [Test]
        public void T56_04_DuplicateNodeIdAndDuplicateChoiceIdAcrossTree_AreRejected()
        {
            const string dupNodeIdJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_DUP_NODE"",
                ""displayName"": ""重复节点"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            { ""nodeId"": ""n1"", ""text"": ""节点一"", ""nextNodeId"": null },
                            { ""nodeId"": ""n1"", ""text"": ""重复节点一"", ""nextNodeId"": null }
                        ]
                    }
                }
            }";

            RoomDataValidationException dupNodeEx = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(dupNodeIdJson, "dup_node.json"));
            StringAssert.Contains("Duplicate dialogue nodeId", dupNodeEx.Message);

            const string dupChoiceAcrossNodesJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_DUP_CHOICE_TREE"",
                ""displayName"": ""跨节点重复选项"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""text"": ""第一层分支"",
                                ""choices"": [
                                    { ""choiceId"": ""shared_choice"", ""label"": ""继续深入"", ""nextNodeId"": ""n2"" }
                                ]
                            },
                            {
                                ""nodeId"": ""n2"",
                                ""text"": ""第二层分支"",
                                ""choices"": [
                                    { ""choiceId"": ""shared_choice"", ""label"": ""同名选项"", ""nextNodeId"": null }
                                ]
                            }
                        ]
                    }
                }
            }";

            RoomDataValidationException dupChoiceEx = Assert.Throws<RoomDataValidationException>(
                () => RoomDatabaseJsonLoader.ParseRoomDefinition(dupChoiceAcrossNodesJson, "dup_choice_tree.json"));
            StringAssert.Contains("Duplicate dialogue choiceId", dupChoiceEx.Message);
            StringAssert.Contains("shared_choice", dupChoiceEx.Message);
        }

        // ==================================================================
        // 5. 全部文本字段禁用 U+25B6 拦截
        // ==================================================================

        [Test]
        public void T56_05_ForbiddenTriangleU25B6_IsRejectedAcrossAllTextFields()
        {
            string[] invalidJsons =
            {
                // 顶层 displayName 含 U+25B6
                $@"{{
                    ""schemaVersion"": 1, ""roomId"": ""ROOM_EVT_BAD_CHAR_1"", ""displayName"": ""测距桩{ForbiddenTriangle}"", ""nodeType"": ""Event"",
                    ""event"": {{ ""dialogueTree"": {{ ""startNodeId"": ""n1"", ""nodes"": [ {{ ""nodeId"": ""n1"", ""text"": ""正常正文"" }} ] }} }}
                }}",
                // 节点 speakerName 含 U+25B6
                $@"{{
                    ""schemaVersion"": 1, ""roomId"": ""ROOM_EVT_BAD_CHAR_2"", ""displayName"": ""测试"", ""nodeType"": ""Event"",
                    ""event"": {{ ""dialogueTree"": {{ ""startNodeId"": ""n1"", ""nodes"": [ {{ ""nodeId"": ""n1"", ""speakerName"": ""终端{ForbiddenTriangle}"", ""text"": ""正常正文"" }} ] }} }}
                }}",
                // 节点 text 含 U+25B6
                $@"{{
                    ""schemaVersion"": 1, ""roomId"": ""ROOM_EVT_BAD_CHAR_3"", ""displayName"": ""测试"", ""nodeType"": ""Event"",
                    ""event"": {{ ""dialogueTree"": {{ ""startNodeId"": ""n1"", ""nodes"": [ {{ ""nodeId"": ""n1"", ""text"": ""{ForbiddenTriangle} 禁止箭头"" }} ] }} }}
                }}",
                // 选项 label 含 U+25B6
                $@"{{
                    ""schemaVersion"": 1, ""roomId"": ""ROOM_EVT_BAD_CHAR_4"", ""displayName"": ""测试"", ""nodeType"": ""Event"",
                    ""event"": {{ ""dialogueTree"": {{ ""startNodeId"": ""n1"", ""nodes"": [ {{ ""nodeId"": ""n1"", ""text"": ""正常"", ""choices"": [ {{ ""choiceId"": ""c1"", ""label"": ""{ForbiddenTriangle} 选项"" }} ] }} ] }} }}
                }}",
                // 旧版 bodyText 含 U+25B6
                $@"{{
                    ""schemaVersion"": 1, ""roomId"": ""ROOM_EVT_BAD_CHAR_5"", ""displayName"": ""测试"", ""nodeType"": ""Event"",
                    ""event"": {{ ""bodyText"": ""{ForbiddenTriangle} 旧正文"", ""choices"": [ {{ ""choiceId"": ""c1"", ""label"": ""继续"", ""resultTexts"": [""结束""] }} ] }}
                }}"
            };

            for (int i = 0; i < invalidJsons.Length; i++)
            {
                RoomDataValidationException ex = Assert.Throws<RoomDataValidationException>(
                    () => RoomDatabaseJsonLoader.ParseRoomDefinition(invalidJsons[i], $"forbidden_{i}.json"),
                    $"Expected U+25B6 rejection for case #{i}.");
                StringAssert.Contains("U+25B6", ex.Message);
            }
        }

        // ==================================================================
        // 6. GrantRelic 未注册 targetId 产出清晰非阻断 warning
        // ==================================================================

        [Test]
        public void T56_06_GrantRelicUnregisteredTargetId_EmitsNonBlockingWarning()
        {
            string rawJson = File.ReadAllText(SamplePylonJsonPath);

            // 使用空 RelicCatalog 模拟 relic_focus_shard / relic_baffle_sheet / relic_alloy_plate 尚未落盘的场景
            var emptyRelicCatalog = new RelicCatalog(Array.Empty<RelicDefinition>());
            EventRoomImportResult res = RoomDatabaseJsonLoader.ImportEventRoom(
                rawJson,
                "ROOM_EVT_无声测距桩.json",
                emptyRelicCatalog);

            Assert.IsTrue(res.Success, "Missing relic targetId should emit non-blocking warning instead of throwing.");
            Assert.IsTrue(res.HasWarnings);
            Assert.IsTrue(res.Warnings.Any(w => w.Contains("relic_focus_shard")), "Expected warning mentioning relic_focus_shard.");
            Assert.IsTrue(res.Warnings.Any(w => w.Contains("relic_baffle_sheet")), "Expected warning mentioning relic_baffle_sheet.");
            Assert.IsTrue(res.Warnings.Any(w => w.Contains("relic_alloy_plate")), "Expected warning mentioning relic_alloy_plate.");

            // 使用默认 RelicCatalog 解析含虚构遗物 ID 的事件时同样记录清晰 warning
            const string unknownRelicJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_UNKNOWN_RELIC"",
                ""displayName"": ""未落盘遗物事件"",
                ""nodeType"": ""Event"",
                ""event"": {
                    ""dialogueTree"": {
                        ""startNodeId"": ""n1"",
                        ""nodes"": [
                            {
                                ""nodeId"": ""n1"",
                                ""text"": ""发现未知遗物。"",
                                ""choices"": [
                                    {
                                        ""choiceId"": ""c_unknown"",
                                        ""label"": ""拾取"",
                                        ""outcomes"": [
                                            { ""kind"": ""GrantRelic"", ""targetId"": ""relic_future_placeholder"", ""value"": 1 }
                                        ]
                                    }
                                ]
                            }
                        ]
                    }
                }
            }";

            EventRoomImportResult unknownRes = RoomDatabaseJsonLoader.ImportEventRoom(
                unknownRelicJson,
                "unknown_relic.json",
                RelicCatalog.Default);
            Assert.IsTrue(unknownRes.Success);
            Assert.AreEqual(1, unknownRes.Warnings.Count);
            StringAssert.Contains("relic_future_placeholder", unknownRes.Warnings[0]);
            StringAssert.Contains("RelicCatalog", unknownRes.Warnings[0]);
        }

        // ==================================================================
        // 7. 4 种 outcome.kind（GrantRelic / DamagePercent / ModifyCurrency / HealPercent）与条件门控结算
        // ==================================================================

        [Test]
        public void T56_07_EventOutcomeExecutor_AllFourKindsAndNarrativeConditionGate()
        {
            string rawJson = File.ReadAllText(SamplePylonJsonPath);
            RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinition(rawJson, "ROOM_EVT_无声测距桩.json");
            DialogueTreeDefinition tree = room.EventPayload.DialogueTree;

            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(5607));

            // --- 分支 1：choice_calibrate_focus（条件门控：寂灭_时空 -> GrantRelic + ModifyCurrency +15） ---
            Assert.IsTrue(tree.TryGetChoice("choice_calibrate_focus", out DialogueChoiceNode calibrateChoice));
            CharacterBase otherUnit = CreateTestUnit("星灵_磐岩黄金", RoleType.Tank, maxHp: 200, initialHp: 200);
            var missingHeroCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(otherUnit) });

            var relics1 = new RelicInventory();
            int currency1 = 40;
            bool blocked = EventOutcomeExecutor.TryExecuteChoice(
                calibrateChoice,
                missingHeroCtx,
                new ICharacterBase[] { otherUnit },
                buffSystem,
                relics1,
                ref currency1,
                out EventOutcomeExecutionReport blockedReport,
                out NarrativeConditionResult blockedCondition);

            Assert.IsFalse(blocked, "Choice gated by unit_in_party:寂灭_时空 should not execute without hero.");
            Assert.IsFalse(blockedCondition.IsSatisfied);
            StringAssert.Contains("寂灭_时空", blockedCondition.PrimaryReason);
            Assert.AreEqual(40, currency1);
            Assert.AreEqual(0, blockedReport.GrantedRelicIds.Count);

            CharacterBase oblivion = CreateTestUnit("寂灭_时空", RoleType.DPS, maxHp: 200, initialHp: 200);
            var withHeroCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(oblivion) });

            bool executed1 = EventOutcomeExecutor.TryExecuteChoice(
                calibrateChoice,
                withHeroCtx,
                new ICharacterBase[] { oblivion },
                buffSystem,
                relics1,
                ref currency1,
                out EventOutcomeExecutionReport report1,
                out NarrativeConditionResult cond1);

            Assert.IsTrue(executed1);
            Assert.IsTrue(cond1.IsSatisfied);
            Assert.AreEqual(55, currency1);
            Assert.AreEqual(15, report1.CurrencyDelta);
            Assert.IsTrue(relics1.Contains("relic_focus_shard"));
            Assert.AreEqual(1, report1.GrantedRelicIds.Count);

            // --- 分支 2：choice_pry_focus（GrantRelic + DamagePercent 0.1） ---
            Assert.IsTrue(tree.TryGetChoice("choice_pry_focus", out DialogueChoiceNode pryChoice));
            CharacterBase unit2 = CreateTestUnit("星灵_疾风落叶", RoleType.Speedster, maxHp: 200, initialHp: 200);
            var relics2 = new RelicInventory();
            int currency2 = 50;
            bool executed2 = EventOutcomeExecutor.TryExecuteChoice(
                pryChoice,
                NarrativeEvaluationContext.Empty,
                new ICharacterBase[] { unit2 },
                buffSystem,
                relics2,
                ref currency2,
                out EventOutcomeExecutionReport report2,
                out _);

            Assert.IsTrue(executed2);
            Assert.IsTrue(relics2.Contains("relic_focus_shard"));
            Assert.AreEqual(20, report2.TotalDamage);
            Assert.AreEqual(180, unit2.CurrentHp);

            // --- 分支 3：choice_exchange_baffle（currency_at_least:25 -> ModifyCurrency -25 + GrantRelic + HealPercent 0.15） ---
            Assert.IsTrue(tree.TryGetChoice("choice_exchange_baffle", out DialogueChoiceNode baffleChoice));
            CharacterBase wounded = CreateTestUnit("星灵_霜星天鹅", RoleType.Speedster, maxHp: 200, initialHp: 120);
            var poorCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(wounded) },
                currency: 10);
            var relics3 = new RelicInventory();
            int currency3 = 10;
            Assert.IsFalse(EventOutcomeExecutor.TryExecuteChoice(
                baffleChoice,
                poorCtx,
                new ICharacterBase[] { wounded },
                buffSystem,
                relics3,
                ref currency3,
                out _,
                out NarrativeConditionResult poorCond));
            Assert.IsFalse(poorCond.IsSatisfied);
            Assert.AreEqual(120, wounded.CurrentHp);

            var richCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(wounded) },
                currency: 60);
            currency3 = 60;
            bool executed3 = EventOutcomeExecutor.TryExecuteChoice(
                baffleChoice,
                richCtx,
                new ICharacterBase[] { wounded },
                buffSystem,
                relics3,
                ref currency3,
                out EventOutcomeExecutionReport report3,
                out _);

            Assert.IsTrue(executed3);
            Assert.AreEqual(35, currency3);
            Assert.AreEqual(-25, report3.CurrencyDelta);
            Assert.IsTrue(relics3.Contains("relic_baffle_sheet"));
            Assert.AreEqual(30, report3.TotalHealed);
            Assert.AreEqual(150, wounded.CurrentHp);

            // --- 分支 4：choice_salvage_plate（经 EventRoomHandler + EventRoomUiAdapter 完整跑通纯 dialogueTree 房间） ---
            var db = new RoomDatabase(new[] { room });
            var router = new RoomUiRouter(db, RoomRegistry.CreateDefault());
            Assert.IsTrue(router.TryStartRoom(MapNodeType.Event, 2, 5607, "ROOM_EVT_无声测距桩", out RoomSession session));
            var adapter = new EventRoomUiAdapter(session, router, withHeroCtx);
            Assert.IsTrue(adapter.UsesDialogueTree);
            Assert.AreEqual(4, adapter.GetCurrentChoices().Count);

            EventRoomResolution resolution = adapter.SelectChoiceById("choice_salvage_plate");
            Assert.AreEqual("choice_salvage_plate", resolution.ChoiceId);
            Assert.AreEqual(2, resolution.ResultLines.Count, "Expected both choice result node and epilogue node text.");
            StringAssert.Contains("星舰蒙皮片", resolution.ResultLines[0]);
            StringAssert.Contains("最后一点残辉", resolution.ResultLines[1]);

            var relics4 = new RelicInventory();
            int currency4 = 0;
            EventOutcomeExecutionReport report4 = EventOutcomeExecutor.Execute(
                resolution.Outcomes,
                new ICharacterBase[] { oblivion },
                buffSystem,
                relics4,
                ref currency4);
            Assert.IsTrue(relics4.Contains("relic_alloy_plate"));
            Assert.AreEqual(10, currency4);
            Assert.AreEqual(10, report4.CurrencyDelta);

            // 验证 EventRoomHandler 也可直接结算纯 dialogueTree 房间
            RoomSession directSession = RoomRegistry.CreateDefault().StartRoom(new RoomContext(room, 2, 5608));
            RoomOutcome directOutcome = RoomRegistry.CreateDefault().CompleteRoom(
                directSession,
                RoomPlayerAction.ForEventChoice("choice_salvage_plate"));
            Assert.AreEqual(RoomOutcomeStatus.Completed, directOutcome.Status);
            Assert.AreEqual(2, directOutcome.ResultTexts.Count);
            Assert.AreEqual(2, directOutcome.EventOutcomes.Count);
        }

        // ==================================================================
        // 8. 旧 Event JSON（无 dialogueTree / 无叙事元数据）向后兼容
        // ==================================================================

        [Test]
        public void T56_08_LegacyEventJsonWithoutDialogueTree_BackwardCompatible()
        {
            const string legacyEventJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_EVT_LEGACY_ONLY"",
                ""displayName"": ""旧式事件节点"",
                ""nodeType"": ""Event"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 100,
                ""event"": {
                    ""bodyText"": ""这是一段旧版事件描述。"",
                    ""choices"": [
                        {
                            ""choiceId"": ""legacy_opt_1"",
                            ""label"": ""侦察并回收"",
                            ""requirementTag"": ""has_scout"",
                            ""resultTexts"": [""旧版第一段结果。"", ""旧版第二段结果。""],
                            ""outcomes"": [
                                { ""kind"": ""ModifyCurrency"", ""targetId"": null, ""value"": 25 },
                                { ""kind"": ""HealPercent"", ""targetId"": null, ""value"": 0.2 }
                            ]
                        }
                    ]
                }
            }";

            EventRoomImportResult res = RoomDatabaseJsonLoader.ImportEventRoom(
                legacyEventJson,
                "legacy_only.json",
                RelicCatalog.Default);

            Assert.IsTrue(res.Success, res.Error);
            Assert.AreEqual(0, res.Warnings.Count);
            Assert.IsFalse(res.Room.EventPayload.HasDialogueTree);
            Assert.AreEqual("这是一段旧版事件描述。", res.Room.EventPayload.BodyText);
            Assert.AreEqual(1, res.Room.EventPayload.Choices.Count);
            Assert.AreEqual("has_scout", res.Room.EventPayload.Choices[0].RequirementTag);

            // 旧版选项走 EventOutcomeExecutor.TryExecuteChoice 兼容 has_scout
            CharacterBase scout = CreateTestUnit("星灵_疾风落叶", RoleType.Speedster, maxHp: 200, initialHp: 100);
            var scoutCtx = new NarrativeEvaluationContext(
                partyUnits: new[] { NarrativePartyUnitInfo.FromCharacter(scout) });
            int currency = 10;
            bool ok = EventOutcomeExecutor.TryExecuteChoice(
                res.Room.EventPayload.Choices[0],
                scoutCtx,
                new ICharacterBase[] { scout },
                buffSystem: null,
                relicInventory: new RelicInventory(),
                ref currency,
                out EventOutcomeExecutionReport report,
                out _);

            Assert.IsTrue(ok);
            Assert.AreEqual(35, currency);
            Assert.AreEqual(40, report.TotalHealed);
            Assert.AreEqual(140, scout.CurrentHp);

            // 往返序列化后依然保持旧格式兼容
            string roundTrip = RoomDatabaseJsonLoader.ToJson(res.Room, indented: true);
            RoomDefinition reparsed = RoomDatabaseJsonLoader.ParseRoomDefinition(roundTrip, "legacy_rt.json");
            Assert.IsFalse(reparsed.EventPayload.HasDialogueTree);
            Assert.AreEqual("旧式事件节点", reparsed.DisplayName);
            Assert.AreEqual(2, reparsed.EventPayload.Choices[0].ResultTexts.Count);
        }

        // ==================================================================
        // 9. 批量目录校验：Assets/Resources/Data/Rooms/Event 全量事件 JSON 全通过
        // ==================================================================

        [Test]
        public void T56_09_BatchDirectoryImport_AllDiskEventRoomsPassCleanly()
        {
            Assert.IsTrue(Directory.Exists(EventRoomsDirectory), $"Event directory not found: {EventRoomsDirectory}");

            EventRoomBatchImportResult batch = RoomDatabaseJsonLoader.ImportEventRoomsFromDirectory(
                EventRoomsDirectory,
                searchPattern: "*.json",
                recursive: false,
                relicCatalog: RelicCatalog.Default);

            Assert.IsTrue(batch.AllPassed, batch.FormatSummary());
            Assert.GreaterOrEqual(batch.PassedCount, 6, "Expected 5 existing Event rooms + ROOM_EVT_无声测距桩.json.");
            Assert.AreEqual(0, batch.FailedCount);
            Assert.AreEqual(0, batch.Warnings.Count, batch.FormatSummary());
            Assert.IsTrue(batch.Database.Contains("ROOM_EVT_无声测距桩"));
            Assert.IsTrue(batch.Database.Contains("ROOM_EVT_星海残响"));
            Assert.IsFalse(batch.FormatSummary().Contains(ForbiddenTriangle));
        }
    }
}
