using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.Core.Serialization;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T85 EditMode 验收测试：Act 2/3 20 层地图与波段、星盘主线遗物隔离、多幕推进与四结局契约。
    /// 1) MapConfigDatabaseJsonLoader 加载 MAP_DEFAULT_ACT1 / ACT2 / ACT3 均合法且零诊断告警；
    /// 2) StageDatabaseJsonLoader.ValidateAgainstRoomDatabase 对三幕各自 L1-L20 零悬空引用、零断层、零重叠；
    /// 3) relic_astrolabe_shard / relic_astrolabe_core 零 warning、BossOnly == true、schemaVersion == 2，
    ///    且 100% 被商店动态商品池与非 Boss 奖励档位（Battle / Elite / Reward）屏蔽；
    /// 4) RunProgressionState 三幕推进、Boss 房间去重、【虚无侵蚀度】钳制与阈值判定、四重结局分支优先级。
    /// </summary>
    [TestFixture]
    public sealed class T85MultiActProgressionAndRelicIsolationTests
    {
        private static string DataDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data");

        private static string MapsDirectory => Path.Combine(DataDirectory, "Maps");

        private static string StagesDirectory => Path.Combine(DataDirectory, "Stages");

        private static string RoomsDirectory => Path.Combine(DataDirectory, "Rooms");

        private static string RelicsDirectory => Path.Combine(DataDirectory, "Relics");

        private static readonly string[] AllActIds =
        {
            MapConfigCatalog.DefaultAct1MapId,
            MapConfigCatalog.DefaultAct2MapId,
            MapConfigCatalog.DefaultAct3MapId
        };

        private static readonly string[] BossOnlyRelicIds =
        {
            RunProgressionState.AstrolabeShardRelicId,
            RunProgressionState.AstrolabeCoreRelicId
        };

        private static readonly string[] NewStageIds =
        {
            "STAGE_ACT2_01_赤道外环",
            "STAGE_ACT2_02_裁定哨列",
            "STAGE_ACT2_03_寂静观测台",
            "STAGE_ACT3_01_孢子暗流",
            "STAGE_ACT3_02_折光冰阵",
            "STAGE_ACT3_03_终局奇点"
        };

        private const int TotalLayers = 20;

        // ==================================================================
        // Part 1: 三幕 20 层地图配置加载校验
        // ==================================================================

        [Test]
        public void T85_01_MapConfigDatabaseJsonLoader_LoadsAct1Act2Act3_AllValidWithZeroWarnings()
        {
            Assert.IsTrue(Directory.Exists(MapsDirectory), "Missing maps directory: " + MapsDirectory);

            MapConfigCatalog catalog = MapConfigDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                MapsDirectory,
                out IReadOnlyList<string> warnings);

            Assert.AreEqual(0, warnings.Count, "地图配置加载出现诊断告警：" + string.Join(" | ", warnings));
            Assert.AreEqual(3, catalog.Count, "Maps/ 目录应恰好包含 ACT1 / ACT2 / ACT3 三份地图配置。");

            for (int i = 0; i < AllActIds.Length; i++)
            {
                string actId = AllActIds[i];
                Assert.IsTrue(catalog.TryGetById(actId, out MapConfigDefinition def), "缺少地图配置：" + actId);
                Assert.IsNotNull(def.Config, "地图配置为空：" + actId);
                Assert.AreEqual(TotalLayers, def.Config.LayerCount, "地图层数应为 20：" + actId);
                Assert.GreaterOrEqual(def.Config.MinNodesPerLayer, 1, "每层最小节点数非法：" + actId);
                Assert.GreaterOrEqual(def.Config.MaxNodesPerLayer, def.Config.MinNodesPerLayer, "每层最大节点数非法：" + actId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName), "地图显示名为空：" + actId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.Description), "地图描述为空：" + actId);
                Assert.IsFalse(def.DisplayName.Contains("\u25B6"), "地图显示名包含禁用符号：" + actId);
                Assert.IsFalse(def.Description.Contains("\u25B6"), "地图描述包含禁用符号：" + actId);
            }

            // 内置默认目录必须与磁盘 JSON 三幕一致（mapId / 层数 / 种子）
            MapConfigCatalog builtIn = MapConfigCatalog.CreateDefault();
            Assert.AreEqual(3, builtIn.Count, "内置默认地图目录应包含三幕。");
            for (int i = 0; i < AllActIds.Length; i++)
            {
                string actId = AllActIds[i];
                Assert.IsTrue(builtIn.TryGetById(actId, out MapConfigDefinition builtInDef), "内置目录缺少地图：" + actId);
                Assert.IsTrue(catalog.TryGetById(actId, out MapConfigDefinition diskDef), "磁盘目录缺少地图：" + actId);
                Assert.AreEqual(builtInDef.Config.LayerCount, diskDef.Config.LayerCount, "内置与磁盘层数不一致：" + actId);
                Assert.AreEqual(builtInDef.Config.Seed, diskDef.Config.Seed, "内置与磁盘随机种子不一致：" + actId);
            }

            Assert.IsTrue(catalog.TryGetById(MapConfigCatalog.DefaultAct2MapId, out MapConfigDefinition act2));
            Assert.IsTrue(catalog.TryGetById(MapConfigCatalog.DefaultAct3MapId, out MapConfigDefinition act3));
            Assert.IsTrue(act2.DisplayName.Contains("第二幕"), "ACT2 显示名应标注第二幕。");
            Assert.IsTrue(act3.DisplayName.Contains("第三幕"), "ACT3 显示名应标注第三幕。");
        }

        // ==================================================================
        // Part 2: 三幕波段 L1-L20 零悬空引用、零断层、零重叠
        // ==================================================================

        [Test]
        public void T85_02_StageCoverage_Act1Act2Act3_L1ToL20_ZeroDanglingZeroGapZeroOverlap()
        {
            Assert.IsTrue(Directory.Exists(StagesDirectory), "Missing stages directory: " + StagesDirectory);
            Assert.IsTrue(Directory.Exists(RoomsDirectory), "Missing rooms directory: " + RoomsDirectory);

            RoomDatabase roomDatabase = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsDirectory, "*.json", recursive: true);
            StageDatabase stageDatabase = StageDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                StagesDirectory,
                out IReadOnlyList<string> stageWarnings,
                "*.json",
                recursive: false);

            Assert.AreEqual(0, stageWarnings.Count, "关卡波段加载出现诊断告警：" + string.Join(" | ", stageWarnings));

            for (int i = 0; i < NewStageIds.Length; i++)
            {
                Assert.IsTrue(stageDatabase.Contains(NewStageIds[i]), "缺少新增关卡波段：" + NewStageIds[i]);
            }

            for (int a = 0; a < AllActIds.Length; a++)
            {
                string actId = AllActIds[a];
                IReadOnlyList<StageDefinition> actStages = stageDatabase.GetStagesByAct(actId);
                Assert.Greater(actStages.Count, 0, "该幕缺少任何关卡波段：" + actId);

                StageCoverageValidationResult result = StageDatabaseJsonLoader.ValidateAgainstRoomDatabase(
                    stageDatabase,
                    roomDatabase,
                    totalLayers: TotalLayers,
                    actId: actId);

                Assert.IsTrue(result.IsValid, actId + " 覆盖校验失败：\n" + result.FormatSummary());
                Assert.IsEmpty(result.Errors, actId + " 存在覆盖错误：\n" + result.FormatSummary());
                Assert.IsEmpty(result.Warnings, actId + " 存在重叠/告警（要求零重叠）：\n" + result.FormatSummary());
                Assert.IsEmpty(result.DanglingRoomIds, actId + " 存在悬空房间引用：" + string.Join(", ", result.DanglingRoomIds));
                Assert.IsEmpty(result.UncoveredLayers, actId + " 存在未覆盖层：" + string.Join(", ", result.UncoveredLayers));

                for (int layer = 1; layer <= TotalLayers; layer++)
                {
                    IReadOnlyList<StageDefinition> stagesForLayer = stageDatabase.GetStagesForLayer(layer, actId);
                    Assert.AreEqual(
                        1,
                        stagesForLayer.Count,
                        actId + " 第 " + layer + " 层应恰好由 1 个波段覆盖（零断层、零重叠）。");
                    Assert.IsTrue(stagesForLayer[0].CoversLayer(layer), actId + " 第 " + layer + " 层波段区间不匹配。");
                }
            }

            // 新增 ACT2 / ACT3 波段必须挂载到对应幕
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(MapConfigCatalog.DefaultAct2MapId, stageDatabase.GetStage(NewStageIds[i]).ActId);
                Assert.AreEqual(MapConfigCatalog.DefaultAct3MapId, stageDatabase.GetStage(NewStageIds[i + 3]).ActId);
            }

            StageDefinition act2BossStage = stageDatabase.GetStage("STAGE_ACT2_03_寂静观测台");
            Assert.AreEqual(20, act2BossStage.LayerMin);
            Assert.AreEqual(20, act2BossStage.LayerMax);
            Assert.IsTrue(act2BossStage.RoomPoolIds.Contains("ROOM_BOSS_寂静观测台"));

            StageDefinition act3BossStage = stageDatabase.GetStage("STAGE_ACT3_03_终局奇点");
            Assert.AreEqual(20, act3BossStage.LayerMin);
            Assert.AreEqual(20, act3BossStage.LayerMax);
            Assert.IsTrue(act3BossStage.RoomPoolIds.Contains("ROOM_BOSS_裂隙核心"));
            Assert.IsTrue(act3BossStage.RoomPoolIds.Contains("ROOM_BOSS_冻结星环"));
        }

        // ==================================================================
        // Part 3: 星盘主线遗物零 warning、BossOnly == true、schemaVersion == 2
        // ==================================================================

        [Test]
        public void T85_03_BossOnlyAstrolabeRelics_ParseZeroWarnings_BossOnlyTrue_SchemaVersion2()
        {
            Assert.IsTrue(Directory.Exists(RelicsDirectory), "Missing relics directory: " + RelicsDirectory);

            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                RelicsDirectory,
                out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count, "Relics/ 目录加载出现诊断告警：" + string.Join(" | ", warnings));

            var expectedRarities = new Dictionary<string, RarityTier>(StringComparer.Ordinal)
            {
                [RunProgressionState.AstrolabeShardRelicId] = RarityTier.TwoStar,
                [RunProgressionState.AstrolabeCoreRelicId] = RarityTier.ThreeStar
            };

            for (int i = 0; i < BossOnlyRelicIds.Length; i++)
            {
                string relicId = BossOnlyRelicIds[i];
                string jsonPath = Path.Combine(RelicsDirectory, relicId + ".json");
                Assert.IsTrue(File.Exists(jsonPath), "缺少星盘主线遗物 JSON：" + jsonPath);

                string text = File.ReadAllText(jsonPath, Encoding.UTF8);
                Assert.IsFalse(text.Contains("\u25B6"), "星盘遗物 JSON 不应包含禁用符号 U+25B6：" + relicId);

                RelicDefinition parsed = RelicDatabaseJsonLoader.ParseRelicDefinitionWithDiagnostics(
                    text,
                    out IReadOnlyList<string> itemWarnings,
                    Path.GetFileName(jsonPath));
                Assert.AreEqual(0, itemWarnings.Count, relicId + " 解析出现告警：" + string.Join(" | ", itemWarnings));
                Assert.AreEqual(relicId, parsed.RelicId);
                Assert.IsTrue(parsed.BossOnly, relicId + " 必须标记 BossOnly == true。");
                Assert.AreEqual(expectedRarities[relicId], parsed.Rarity, relicId + " 星级档位不符合预期。");

                Dictionary<string, object> root = SimpleJsonReader.ParseObject(text, Path.GetFileName(jsonPath));
                Assert.IsTrue(root.ContainsKey("schemaVersion"), relicId + " JSON 缺少 schemaVersion。");
                Assert.AreEqual(
                    2,
                    SimpleJsonReader.RequireInt(root, "schemaVersion", "$.schemaVersion", Path.GetFileName(jsonPath)),
                    relicId + " schemaVersion 必须为 2。");
                Assert.IsTrue(root.ContainsKey("bossOnly"), relicId + " JSON 缺少 bossOnly 字段。");
                Assert.IsTrue(
                    SimpleJsonReader.OptionalBool(root, "bossOnly", false, "$.bossOnly", Path.GetFileName(jsonPath)),
                    relicId + " JSON bossOnly 必须为 true。");
                Assert.IsTrue(root.ContainsKey("triggerEffects"), relicId + " JSON 缺少 triggerEffects。");

                Assert.IsTrue(catalog.TryGetById(relicId, out RelicDefinition fromCatalog), "目录加载缺少：" + relicId);
                Assert.IsTrue(fromCatalog.BossOnly, relicId + " 目录加载 BossOnly 应为 true。");
            }

            // 全库仅这两件 BossOnly 主线遗物
            string[] bossOnlyInCatalog = catalog.All
                .Where(r => r.BossOnly)
                .Select(r => r.RelicId)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            string[] expectedSorted = BossOnlyRelicIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(expectedSorted, bossOnlyInCatalog, "全库 BossOnly 遗物集合应恰好为星盘·碎片与星盘。");

            // 内置目录同步标记 BossOnly
            RelicCatalog builtIn = RelicCatalog.CreateDefault();
            for (int i = 0; i < BossOnlyRelicIds.Length; i++)
            {
                string relicId = BossOnlyRelicIds[i];
                Assert.IsTrue(builtIn.TryGetById(relicId, out RelicDefinition builtInRelic), "内置目录缺少：" + relicId);
                Assert.IsTrue(builtInRelic.BossOnly, "内置目录 BossOnly 未同步：" + relicId);
            }

            // 彩蛋专属遗物 relic_ultimate 的 easterEggOnly 字段应被无告警解析并同步至内置目录
            Assert.IsTrue(catalog.TryGetById("relic_ultimate", out RelicDefinition ultimateRelic), "目录缺少彩蛋遗物 relic_ultimate。");
            Assert.IsTrue(ultimateRelic.EasterEggOnly, "relic_ultimate 必须标记 EasterEggOnly == true。");
            Assert.IsTrue(builtIn.TryGetById("relic_ultimate", out RelicDefinition builtInUltimate), "内置目录缺少彩蛋遗物 relic_ultimate。");
            Assert.IsTrue(builtInUltimate.EasterEggOnly, "内置目录 EasterEggOnly 未同步：relic_ultimate。");
            Assert.AreEqual(RarityTier.ThreeStar, ultimateRelic.Rarity, "relic_ultimate 应为 3 星。");
        }

        // ==================================================================
        // Part 4: 商店动态商品池 100% 屏蔽 BossOnly 主线遗物
        // ==================================================================

        [Test]
        public void T85_04_ShopDynamicRelicOffers_AlwaysExcludeBossOnlyRelics()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            var bossOnlySet = new HashSet<string>(BossOnlyRelicIds, StringComparer.Ordinal);

            int totalOffersChecked = 0;
            int[] layers = { 2, 6 };

            for (int seed = 1; seed <= 200; seed++)
            {
                for (int l = 0; l < layers.Length; l++)
                {
                    int layer = layers[l];
                    IReadOnlyList<ShopItemOfferDefinition> offers = ShopRoomController.RollDynamicRelicOffers(
                        catalog,
                        Array.Empty<string>(),
                        slotCount: 4,
                        currentLayer: layer,
                        random: new SeededRandomSource(seed * 37 + layer));

                    Assert.LessOrEqual(offers.Count, 4, "动态商品数量不应超过槽位数。");
                    var seenInRoll = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < offers.Count; i++)
                    {
                        string targetId = offers[i].TargetId;
                        Assert.IsFalse(string.IsNullOrWhiteSpace(targetId), "动态遗物商品缺少 targetId。");
                        Assert.IsTrue(seenInRoll.Add(targetId), "同一次动态抽取出现重复遗物：" + targetId);
                        Assert.IsFalse(bossOnlySet.Contains(targetId), "商店动态池泄漏 BossOnly 主线遗物：" + targetId);
                        Assert.IsTrue(catalog.TryGetById(targetId, out RelicDefinition relic));
                        Assert.IsFalse(relic.BossOnly, "商店动态池出现了 BossOnly == true 的遗物：" + targetId);
                        Assert.AreNotEqual(RarityTier.ThreeStar, relic.Rarity, "商店动态池不得出现 3 星遗物：" + targetId);
                        totalOffersChecked++;
                    }
                }
            }

            Assert.Greater(totalOffersChecked, 0, "商店动态池应至少产出过商品用于校验。");

            // 极端隔离：持有全部非 BossOnly 遗物后，仅剩两件 BossOnly 时池必须为空
            string[] ownedNonBossOnly = catalog.All
                .Where(r => !r.BossOnly)
                .Select(r => r.RelicId)
                .ToArray();
            for (int l = 0; l < layers.Length; l++)
            {
                IReadOnlyList<ShopItemOfferDefinition> empty = ShopRoomController.RollDynamicRelicOffers(
                    catalog,
                    ownedNonBossOnly,
                    slotCount: 4,
                    currentLayer: layers[l],
                    random: new SeededRandomSource(9000 + l));
                Assert.AreEqual(0, empty.Count, "仅剩 BossOnly 主线遗物时商店动态池必须返回空。");
            }
        }

        // ==================================================================
        // Part 5: RewardPoolResolver 非 Boss 档位 100% 屏蔽 BossOnly 主线遗物
        // ==================================================================

        [Test]
        public void T85_05_RewardPoolResolver_NonBossTiers_ExcludeBossOnlyRelics_WhileBossKeepsThem()
        {
            RelicCatalog catalog = RelicDatabaseJsonLoader.LoadFromDirectory(RelicsDirectory);
            var resolver = new RewardPoolResolver(catalog);
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(7));
            var bossOnlySet = new HashSet<string>(BossOnlyRelicIds, StringComparer.Ordinal);

            MapNodeType[] nonBossTiers = { MapNodeType.Battle, MapNodeType.Elite, MapNodeType.Reward };
            int nonBossRelicRolls = 0;

            for (int seed = 1; seed <= 120; seed++)
            {
                for (int t = 0; t < nonBossTiers.Length; t++)
                {
                    MapNodeType nodeType = nonBossTiers[t];
                    NodeRewardBundle bundle = nodeType == MapNodeType.Battle
                        ? resolver.ResolveRewardsWithAntiRepeatAndPity(
                            MapNodeType.Battle,
                            buffSystem,
                            new SeededRandomSource(seed * 61),
                            ownedRelicIds: Array.Empty<string>(),
                            baseRelicChance: 0.0,
                            noRelicStreakCount: 3)
                        : resolver.ResolveRewards(
                            nodeType,
                            buffSystem,
                            new SeededRandomSource(seed * 67));

                    if (bundle.GuaranteedRelic != null)
                    {
                        Assert.IsFalse(bossOnlySet.Contains(bundle.GuaranteedRelic.RelicId), nodeType + " 必得遗物泄漏 BossOnly：" + bundle.GuaranteedRelic.RelicId);
                        Assert.IsFalse(bundle.GuaranteedRelic.BossOnly, nodeType + " 必得遗物 BossOnly 应为 false。");
                    }

                    for (int i = 0; i < bundle.RelicChoices.Count; i++)
                    {
                        RelicDefinition relic = bundle.RelicChoices[i];
                        Assert.IsFalse(bossOnlySet.Contains(relic.RelicId), nodeType + " 候选遗物泄漏 BossOnly：" + relic.RelicId);
                        Assert.IsFalse(relic.BossOnly, nodeType + " 候选遗物 BossOnly 应为 false。");
                        nonBossRelicRolls++;
                    }
                }
            }

            Assert.Greater(nonBossRelicRolls, 0, "非 Boss 档位应至少产出过遗物候选用于校验。");

            // 极端隔离：持有全部非 BossOnly 遗物后，非 Boss 三档必须返回空遗物且不泄漏
            string[] ownedNonBossOnly = catalog.All
                .Where(r => !r.BossOnly)
                .Select(r => r.RelicId)
                .ToArray();

            NodeRewardBundle eliteExhausted = resolver.ResolveRewards(
                MapNodeType.Elite, buffSystem, new SeededRandomSource(9101), ownedRelicIds: ownedNonBossOnly);
            Assert.IsFalse(eliteExhausted.HasRelicReward, "Elite 不得在仅剩 BossOnly 遗物时产出遗物。");

            NodeRewardBundle rewardExhausted = resolver.ResolveRewards(
                MapNodeType.Reward, buffSystem, new SeededRandomSource(9102), ownedRelicIds: ownedNonBossOnly);
            Assert.IsFalse(rewardExhausted.HasRelicReward, "Reward 不得在仅剩 BossOnly 遗物时产出遗物。");

            NodeRewardBundle battleExhausted = resolver.ResolveRewardsWithAntiRepeatAndPity(
                MapNodeType.Battle,
                buffSystem,
                new SeededRandomSource(9103),
                ownedRelicIds: ownedNonBossOnly,
                noRelicStreakCount: 5);
            Assert.IsFalse(battleExhausted.HasRelicReward, "Battle 保底不得在仅剩 BossOnly 遗物时产出遗物。");

            // Boss 档位仍然保留 BossOnly 主线遗物产出能力
            NodeRewardBundle bossBundle = resolver.ResolveRewards(
                MapNodeType.Boss, buffSystem, new SeededRandomSource(9104), ownedRelicIds: ownedNonBossOnly);
            Assert.IsTrue(bossBundle.HasRelicReward, "Boss 档位应仍可产出 BossOnly 主线遗物。");
            Assert.IsNotNull(bossBundle.GuaranteedRelic);
            Assert.IsTrue(bossBundle.GuaranteedRelic.BossOnly, "Boss 档位必得遗物应为 BossOnly 主线遗物。");
            Assert.IsTrue(bossOnlySet.Contains(bossBundle.GuaranteedRelic.RelicId));
        }

        // ==================================================================
        // Part 6: RunProgressionState 三幕推进与 Boss 房间去重
        // ==================================================================

        [Test]
        public void T85_06_RunProgressionState_ThreeActProgression_AndBossRoomDedup()
        {
            var state = new RunProgressionState();

            CollectionAssert.AreEqual(AllActIds, state.ActOrder.ToArray(), "默认三幕顺序应为 ACT1 > ACT2 > ACT3。");
            Assert.AreEqual(0, state.CurrentActIndex);
            Assert.AreEqual(MapConfigCatalog.DefaultAct1MapId, state.CurrentActId);
            Assert.IsFalse(state.IsFinalAct);
            Assert.AreEqual(0, state.DefeatedBossRoomIds.Count, "初始击败 Boss 记录应为空。");
            Assert.IsFalse(state.HasAstrolabeShard);
            Assert.IsFalse(state.HasAstrolabeCore);
            Assert.IsNull(state.ResolvedEnding);

            Assert.IsTrue(state.TryAdvanceToNextAct(out string nextAct1), "Act1 > Act2 推进应成功。");
            Assert.AreEqual(MapConfigCatalog.DefaultAct2MapId, nextAct1);
            Assert.AreEqual(1, state.CurrentActIndex);
            Assert.AreEqual(MapConfigCatalog.DefaultAct2MapId, state.CurrentActId);
            Assert.IsFalse(state.IsFinalAct);

            Assert.IsTrue(state.TryAdvanceToNextAct(out string nextAct2), "Act2 > Act3 推进应成功。");
            Assert.AreEqual(MapConfigCatalog.DefaultAct3MapId, nextAct2);
            Assert.AreEqual(2, state.CurrentActIndex);
            Assert.AreEqual(MapConfigCatalog.DefaultAct3MapId, state.CurrentActId);
            Assert.IsTrue(state.IsFinalAct);

            Assert.IsFalse(state.TryAdvanceToNextAct(out string terminalNext), "最后一幕之后不得再推进。");
            Assert.IsNull(terminalNext);
            Assert.AreEqual(2, state.CurrentActIndex, "超出最后一幕时索引应保持不变。");

            Assert.IsTrue(state.TrySetCurrentActById("  " + MapConfigCatalog.DefaultAct1MapId + "  "));
            Assert.AreEqual(0, state.CurrentActIndex);
            Assert.IsFalse(state.TrySetCurrentActById("MAP_NOT_EXISTS"));
            Assert.IsFalse(state.TrySetCurrentActById("   "));
            Assert.AreEqual(0, state.CurrentActIndex, "无效 actId 不应改变当前幕。");

            // DefeatedBossRoomIds 去重、去空白并保持首次击败顺序
            Assert.IsTrue(state.RecordDefeatedBossRoom("ROOM_BOSS_九重齿轮"));
            Assert.IsFalse(state.RecordDefeatedBossRoom("ROOM_BOSS_九重齿轮"), "重复 Boss 房间应被忽略。");
            Assert.IsFalse(state.RecordDefeatedBossRoom("  ROOM_BOSS_九重齿轮  "), "带空白的重复 Boss 房间应被忽略。");
            Assert.IsFalse(state.RecordDefeatedBossRoom(null));
            Assert.IsFalse(state.RecordDefeatedBossRoom("   "));
            Assert.IsTrue(state.RecordDefeatedBossRoom("ROOM_BOSS_寂静观测台"));
            Assert.IsTrue(state.RecordDefeatedBossRoom(" ROOM_BOSS_裂隙核心 "));

            CollectionAssert.AreEqual(
                new[] { "ROOM_BOSS_九重齿轮", "ROOM_BOSS_寂静观测台", "ROOM_BOSS_裂隙核心" },
                state.DefeatedBossRoomIds.ToArray(),
                "Boss 房间记录应去重并保持击败顺序。");
            Assert.AreEqual(3, state.ActOrder.Count);
            Assert.AreEqual(3, state.DefeatedBossRoomIds.Count);

            // 构造参数校验
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunProgressionState(voidErosionThreshold: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunProgressionState(voidErosionThreshold: -10));
            Assert.Throws<ArgumentException>(() => new RunProgressionState(actOrder: Array.Empty<string>()));
            Assert.Throws<ArgumentException>(() => new RunProgressionState(actOrder: new[] { "MAP_A", "MAP_A" }));
            Assert.Throws<ArgumentException>(() => new RunProgressionState(actOrder: new[] { "MAP_A", "   " }));
            Assert.AreEqual(0, new RunProgressionState(initialVoidErosion: -50).VoidErosion, "初始负侵蚀度应钳制为 0。");

            // 自定义多幕顺序同样遵循顺序推进
            var custom = new RunProgressionState(actOrder: new[] { "MAP_X", "MAP_Y" });
            Assert.IsTrue(custom.TryAdvanceToNextAct(out string customNext));
            Assert.AreEqual("MAP_Y", customNext);
            Assert.IsTrue(custom.IsFinalAct);
            Assert.IsFalse(custom.TryAdvanceToNextAct(out _));
        }

        // ==================================================================
        // Part 7: 虚无侵蚀度增减、钳制与阈值判定
        // ==================================================================

        [Test]
        public void T85_07_RunProgressionState_VoidErosionAdjustClampAndThreshold()
        {
            var state = new RunProgressionState();

            Assert.AreEqual(0, state.VoidErosion);
            Assert.AreEqual(RunProgressionState.DefaultVoidErosionThreshold, state.VoidErosionThreshold);
            Assert.AreEqual(100, state.VoidErosionThreshold);
            Assert.IsFalse(state.IsVoidErosionAtThreshold);

            Assert.AreEqual(40, state.AdjustVoidErosion(40));
            Assert.AreEqual(40, state.VoidErosion);
            Assert.IsFalse(state.IsVoidErosionAtThreshold);

            Assert.AreEqual(0, state.AdjustVoidErosion(-999), "侵蚀度下限应钳制为 0。");
            Assert.AreEqual(0, state.AdjustVoidErosion(-1));

            Assert.AreEqual(99, state.AdjustVoidErosion(99));
            Assert.IsFalse(state.IsVoidErosionAtThreshold, "99 未达到阈值 100，不应触发绝望。");

            Assert.AreEqual(100, state.AdjustVoidErosion(1));
            Assert.IsTrue(state.IsVoidErosionAtThreshold, "恰好达到阈值 100 应触发绝望判定。");

            state.SetVoidErosion(50);
            Assert.AreEqual(50, state.VoidErosion);
            Assert.IsFalse(state.IsVoidErosionAtThreshold);

            Assert.AreEqual(int.MaxValue, state.AdjustVoidErosion(int.MaxValue), "大额增量应钳制为 int.MaxValue 而非溢出。");
            Assert.IsTrue(state.IsVoidErosionAtThreshold);

            Assert.AreEqual(0, state.AdjustVoidErosion(-int.MaxValue), "极大负增量应钳制回 0。");
            state.SetVoidErosion(-25);
            Assert.AreEqual(0, state.VoidErosion, "SetVoidErosion 负值应钳制为 0。");

            var custom = new RunProgressionState(voidErosionThreshold: 30, initialVoidErosion: 29);
            Assert.AreEqual(30, custom.VoidErosionThreshold);
            Assert.AreEqual(29, custom.VoidErosion);
            Assert.IsFalse(custom.IsVoidErosionAtThreshold);
            Assert.AreEqual(30, custom.AdjustVoidErosion(1));
            Assert.IsTrue(custom.IsVoidErosionAtThreshold);
        }

        // ==================================================================
        // Part 8: 四重结局（轮回 / 一瞬 / 重启 / 绝望）分支优先级与文案
        // ==================================================================

        [Test]
        public void T85_08_RunProgressionState_FourEndings_BranchPriorityAndDisplay()
        {
            var state = new RunProgressionState();

            // 1) 默认：修复星盘·轮回
            Assert.AreEqual(RunEndingType.AstrolabeRestoredCycle, state.ResolveEnding(defeatedHiddenBoss: false));
            Assert.AreEqual(RunEndingType.AstrolabeRestoredCycle, state.ResolvedEnding);

            // 仅击败隐藏 Boss 但未集齐完整星盘仍为轮回
            Assert.AreEqual(RunEndingType.AstrolabeRestoredCycle, state.ResolveEnding(defeatedHiddenBoss: true));

            // 仅持有碎片不足以触发一瞬
            state.MarkAstrolabeShardAcquired();
            Assert.IsTrue(state.HasAstrolabeShard);
            Assert.IsFalse(state.HasAstrolabeCore);
            Assert.AreEqual(RunEndingType.AstrolabeRestoredCycle, state.ResolveEnding(defeatedHiddenBoss: true));

            // 2) 集齐完整星盘并击败隐藏终局 Boss：修复星盘·一瞬
            state.MarkAstrolabeCoreAcquired();
            Assert.IsTrue(state.HasAstrolabeCore);
            Assert.AreEqual(RunEndingType.AstrolabeRestoredMoment, state.ResolveEnding(defeatedHiddenBoss: true));
            Assert.AreEqual(RunEndingType.AstrolabeRestoredMoment, state.ResolvedEnding);

            // 集齐完整星盘但未击败隐藏 Boss：仍为轮回
            Assert.AreEqual(RunEndingType.AstrolabeRestoredCycle, state.ResolveEnding(defeatedHiddenBoss: false));

            // 3) 主动毁盘优先于一瞬：星盘毁灭·重启
            state.SetChooseDestroyAstrolabe(true);
            Assert.IsTrue(state.ChooseDestroyAstrolabe);
            Assert.AreEqual(RunEndingType.AstrolabeDestroyedReboot, state.ResolveEnding(defeatedHiddenBoss: true));
            Assert.AreEqual(RunEndingType.AstrolabeDestroyedReboot, state.ResolvedEnding);

            // 4) 虚无侵蚀达阈值优先级最高：星盘毁灭·绝望
            state.SetVoidErosion(state.VoidErosionThreshold);
            Assert.IsTrue(state.IsVoidErosionAtThreshold);
            Assert.AreEqual(RunEndingType.AstrolabeDestroyedDespair, state.ResolveEnding(defeatedHiddenBoss: true));
            Assert.AreEqual(RunEndingType.AstrolabeDestroyedDespair, state.ResolvedEnding);

            // 显式重载：四种分支组合判定
            var explicitState = new RunProgressionState();
            explicitState.SetVoidErosion(explicitState.VoidErosionThreshold);
            Assert.AreEqual(
                RunEndingType.AstrolabeDestroyedDespair,
                explicitState.ResolveEnding(defeatedHiddenBoss: true, hasCompleteAstrolabe: true, chooseDestroyAstrolabe: true),
                "虚无侵蚀达到阈值时应优先判定为绝望。");
            var cleanState = new RunProgressionState();
            Assert.AreEqual(
                RunEndingType.AstrolabeDestroyedReboot,
                cleanState.ResolveEnding(defeatedHiddenBoss: true, hasCompleteAstrolabe: true, chooseDestroyAstrolabe: true),
                "毁盘抉择应优先于一瞬。");
            Assert.AreEqual(
                RunEndingType.AstrolabeDestroyedReboot,
                cleanState.ResolveEnding(defeatedHiddenBoss: false, hasCompleteAstrolabe: false, chooseDestroyAstrolabe: true));
            Assert.AreEqual(
                RunEndingType.AstrolabeRestoredMoment,
                cleanState.ResolveEnding(defeatedHiddenBoss: true, hasCompleteAstrolabe: true, chooseDestroyAstrolabe: false));
            Assert.AreEqual(
                RunEndingType.AstrolabeRestoredCycle,
                cleanState.ResolveEnding(defeatedHiddenBoss: true, hasCompleteAstrolabe: false, chooseDestroyAstrolabe: false));
            Assert.AreEqual(
                RunEndingType.AstrolabeRestoredCycle,
                cleanState.ResolveEnding(defeatedHiddenBoss: false, hasCompleteAstrolabe: true, chooseDestroyAstrolabe: false));

            // SyncOwnedRelics 同步主线遗物持有标记
            var synced = new RunProgressionState();
            synced.SyncOwnedRelics(new[] { " relic_astrolabe_shard ", "", "unrelated_relic" });
            Assert.IsTrue(synced.HasAstrolabeShard);
            Assert.IsFalse(synced.HasAstrolabeCore);
            synced.SyncOwnedRelics(new[] { RunProgressionState.AstrolabeCoreRelicId });
            Assert.IsTrue(synced.HasAstrolabeCore);

            // 四重结局名称与黑匣子文案
            var expectedNames = new Dictionary<RunEndingType, string>
            {
                [RunEndingType.AstrolabeRestoredCycle] = "星盘修复·轮回",
                [RunEndingType.AstrolabeRestoredMoment] = "星盘修复·一瞬",
                [RunEndingType.AstrolabeDestroyedReboot] = "星盘毁灭·重启",
                [RunEndingType.AstrolabeDestroyedDespair] = "星盘毁灭·绝望"
            };
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<RunEndingType, string> pair in expectedNames)
            {
                string displayName = RunProgressionState.GetEndingDisplayName(pair.Key);
                Assert.AreEqual(pair.Value, displayName, "结局名称不匹配：" + pair.Key);
                Assert.IsTrue(seenNames.Add(displayName), "结局名称应互不重复。");

                string blackbox = RunProgressionState.GetEndingBlackboxText(pair.Key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(blackbox), "结局黑匣子文案不得为空：" + pair.Key);
                Assert.IsFalse(blackbox.Contains("\u25B6"), "结局黑匣子文案不得包含禁用符号 U+25B6：" + pair.Key);
            }

            string transitionToAct2 = RunProgressionState.GetActTransitionBlackboxText(
                MapConfigCatalog.DefaultAct1MapId, MapConfigCatalog.DefaultAct2MapId, "星盘·碎片");
            Assert.IsTrue(transitionToAct2.Contains("第二幕"));
            Assert.IsTrue(transitionToAct2.Contains("星盘·碎片"));
            Assert.IsFalse(transitionToAct2.Contains("\u25B6"));

            string transitionToAct3 = RunProgressionState.GetActTransitionBlackboxText(
                MapConfigCatalog.DefaultAct2MapId, MapConfigCatalog.DefaultAct3MapId, "星盘·碎片");
            Assert.IsTrue(transitionToAct3.Contains("第三幕"));
            Assert.IsFalse(transitionToAct3.Contains("\u25B6"));
        }
    }
}
