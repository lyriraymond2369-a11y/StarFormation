using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Config;
using StarGrid.Core.Grid;
using StarGrid.Core.Stage;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T09 验收测试：关卡/Boss/Buff 只读配置数据化（ConfigDataDto / DefaultConfigSnapshot / ConfigDataSerializer）。
    /// 校验：纯 C# 零 UnityEngine 依赖与只读封装、默认快照与现有硬编码基准 100% 等价、
    /// JSON 序列化/反序列化往返一致、非法配置严格拦截。
    /// </summary>
    [TestFixture]
    public class T09ConfigDataTests
    {
        // ==================================================================
        // 1. 架构与只读封装契约
        // ==================================================================

        [Test]
        public void ConfigDataTypes_ResideInCoreAssembly_WithoutUnityEngineReferences()
        {
            Assembly coreAssembly = typeof(ConfigDataDto).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);
            Assert.AreSame(coreAssembly, typeof(DefaultConfigSnapshot).Assembly);
            Assert.AreSame(coreAssembly, typeof(ConfigDataSerializer).Assembly);

            string[] offending = coreAssembly
                .GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(name => name.StartsWith("UnityEngine", StringComparison.Ordinal)
                    || name.StartsWith("UnityEditor", StringComparison.Ordinal))
                .ToArray();

            CollectionAssert.IsEmpty(offending, "StarGrid.Core 不得引用 UnityEngine/UnityEditor: " + string.Join(", ", offending));
        }

        [Test]
        public void ConfigDataDtos_AreSealed_WithPrivateInstanceFieldsAndNoPublicSetters()
        {
            Type[] dtoTypes =
            {
                typeof(ConfigDataDto),
                typeof(GridRuleConfigDto),
                typeof(StageWaveConfigDto),
                typeof(EnemySpawnConfigDto),
                typeof(BossPhaseConfigDto),
                typeof(BuffConfigDto),
                typeof(ConfigValidationException)
            };

            const BindingFlags fieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

            foreach (Type type in dtoTypes)
            {
                Assert.IsTrue(type.IsSealed, type.Name + " 应为 sealed。");

                foreach (FieldInfo field in type.GetFields(fieldFlags))
                {
                    Assert.IsTrue(field.IsPrivate, type.Name + " 实例字段必须为 private: " + field.Name);
                }

                foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    Assert.IsNull(prop.GetSetMethod(false), type.Name + " 属性不应暴露公开 setter: " + prop.Name);
                }
            }
        }

        [Test]
        public void ConfigDataDto_CollectionsAreReadOnly_AndDefensivelyCopied()
        {
            ConfigDataDto snapshot = DefaultConfigSnapshot.Create();

            Assert.IsTrue(snapshot.Stages is IList<StageWaveConfigDto> stagesList && stagesList.IsReadOnly);
            Assert.IsTrue(snapshot.Buffs is IList<BuffConfigDto> buffsList && buffsList.IsReadOnly);
            foreach (StageWaveConfigDto stage in snapshot.Stages)
            {
                Assert.IsTrue(stage.Enemies is IList<EnemySpawnConfigDto> enemiesList && enemiesList.IsReadOnly);
            }

            // 验证外部列表修改不会污染已构造 DTO
            var mutableStages = new List<StageWaveConfigDto>(snapshot.Stages);
            var mutableBuffs = new List<BuffConfigDto>(snapshot.Buffs);
            var built = new ConfigDataDto(
                ConfigDataDto.CurrentSchemaVersion,
                snapshot.GridRules,
                mutableStages,
                snapshot.BossPhase,
                mutableBuffs);

            mutableStages.Clear();
            mutableBuffs.Clear();

            Assert.AreEqual(3, built.Stages.Count);
            Assert.AreEqual(snapshot.Buffs.Count, built.Buffs.Count);
        }

        // ==================================================================
        // 2. 默认快照与现有硬编码基准 100% 等价
        // ==================================================================

        [Test]
        public void DefaultSnapshot_GridRules_MatchesGameConfigDefault()
        {
            ConfigDataDto snapshot = DefaultConfigSnapshot.Create();
            GameConfig converted = snapshot.ToGameConfig();

            Assert.AreEqual(ConfigDataDto.CurrentSchemaVersion, snapshot.SchemaVersion);
            Assert.AreEqual(GameConfig.Default.Rows, converted.Rows);
            Assert.AreEqual(GameConfig.Default.Cols, converted.Cols);
            Assert.AreEqual(GameConfig.Default.MaxDeployedUnits, converted.MaxDeployedUnits);
            Assert.AreEqual(GameConfig.Default.TotalStages, converted.TotalStages);
            Assert.AreEqual(GameConfig.Default.MaxRounds, converted.MaxRounds);
        }

        [Test]
        public void DefaultSnapshot_ThreeStagesAndColumnMajorSlots_MatchHardcodedBaseline()
        {
            ConfigDataDto snapshot = DefaultConfigSnapshot.Create();
            Assert.AreEqual(3, snapshot.Stages.Count);

            // Stage 1: 前排 1/2，中排 4
            Assert.IsTrue(snapshot.TryGetStage(1, out StageWaveConfigDto s1));
            Assert.AreEqual(3, s1.Enemies.Count);
            AssertEnemy(s1.Enemies[0], "S1_铁盾哨兵", RoleType.Tank, 1, expectedCol: 0, expectedRow: 0, 145, 20, 12, 8, false);
            AssertEnemy(s1.Enemies[1], "S1_齿轮步兵", RoleType.Balanced, 2, expectedCol: 0, expectedRow: 1, 120, 22, 10, 10, false);
            AssertEnemy(s1.Enemies[2], "S1_星火射手", RoleType.DPS, 4, expectedCol: 1, expectedRow: 0, 95, 28, 6, 12, false);

            // Stage 2: 前排 1/3，中排 5，后排 8
            Assert.IsTrue(snapshot.TryGetStage(2, out StageWaveConfigDto s2));
            Assert.AreEqual(4, s2.Enemies.Count);
            AssertEnemy(s2.Enemies[0], "S2_重甲卫士A", RoleType.Tank, 1, expectedCol: 0, expectedRow: 0, 175, 22, 15, 9, false);
            AssertEnemy(s2.Enemies[1], "S2_重甲卫士B", RoleType.Tank, 3, expectedCol: 0, expectedRow: 2, 175, 22, 15, 9, false);
            AssertEnemy(s2.Enemies[2], "S2_裂隙炮手", RoleType.DPS, 5, expectedCol: 1, expectedRow: 1, 115, 34, 8, 13, false);
            AssertEnemy(s2.Enemies[3], "S2_脉冲斥候", RoleType.Speedster, 8, expectedCol: 2, expectedRow: 1, 100, 25, 7, 20, false);

            // Stage 3: 前排 1/3，中排 5 (Boss)
            Assert.IsTrue(snapshot.TryGetStage(3, out StageWaveConfigDto s3));
            Assert.AreEqual(3, s3.Enemies.Count);
            AssertEnemy(s3.Enemies[0], "S3_核心护盾A", RoleType.Tank, 1, expectedCol: 0, expectedRow: 0, 165, 21, 12, 9, false);
            AssertEnemy(s3.Enemies[1], "S3_核心护盾B", RoleType.Tank, 3, expectedCol: 0, expectedRow: 2, 165, 21, 12, 9, false);
            AssertEnemy(s3.Enemies[2], "BOSS_九重齿轮主脑", RoleType.Balanced, 5, expectedCol: 1, expectedRow: 1, 460, 34, 12, 15, true);

            Assert.IsFalse(snapshot.TryGetStage(0, out _));
            Assert.IsFalse(snapshot.TryGetStage(4, out _));
        }

        [Test]
        public void DefaultSnapshot_BossPhaseConfig_IsBehaviorallyIdenticalToHardcodedBossController()
        {
            ConfigDataDto snapshot = DefaultConfigSnapshot.Create();
            BossPhaseConfigDto bossCfg = snapshot.BossPhase;

            Assert.AreEqual("BOSS_九重齿轮主脑", bossCfg.BossUnitId);
            Assert.AreEqual(0.66, bossCfg.Phase1MinHpRatio, 1e-12);
            Assert.AreEqual(0.33, bossCfg.Phase2MinHpRatio, 1e-12);
            Assert.IsTrue(bossCfg.Phase2DodgeOnEvenRounds);
            Assert.AreEqual(1, bossCfg.OverloadStacksPerRound);
            Assert.AreEqual(0.05, bossCfg.OverloadDamageRatioPerStack, 1e-12);

            // 逐血量与回合比对硬编码默认构造 vs 注入 BossPhaseConfigDto 构造
            int[] testHps = { 100, 67, 66, 50, 34, 33, 20, 1, 0 };
            foreach (int hp in testHps)
            {
                CharacterBase bossDefault = CreateUnit("B1", TeamSide.Enemy, 5, 100, hp);
                CharacterBase bossFromDto = CreateUnit("B2", TeamSide.Enemy, 5, 100, hp);
                var ctrlDefault = new BossPhaseController(bossDefault);
                var ctrlFromDto = new BossPhaseController(bossFromDto, bossCfg);

                Assert.AreEqual(ctrlDefault.EvaluatePhase(), ctrlFromDto.EvaluatePhase(), "HP=" + hp);
                for (int round = 0; round <= 6; round++)
                {
                    Assert.AreEqual(
                        ctrlDefault.IsPhaseShiftDodgeActive(round),
                        ctrlFromDto.IsPhaseShiftDodgeActive(round),
                        $"HP={hp}, round={round}");
                }

                CharacterBase targetA = CreateUnit("T1", TeamSide.Player, 1, 200, 200);
                CharacterBase targetB = CreateUnit("T2", TeamSide.Player, 2, 120, 120);
                for (int tick = 0; tick < 3; tick++)
                {
                    Assert.AreEqual(ctrlDefault.AdvanceOverloadStack(), ctrlFromDto.AdvanceOverloadStack());
                    Assert.AreEqual(ctrlDefault.ComputeOverloadTickDamage(targetA), ctrlFromDto.ComputeOverloadTickDamage(targetA));
                    Assert.AreEqual(ctrlDefault.ComputeOverloadTickDamage(targetB), ctrlFromDto.ComputeOverloadTickDamage(targetB));
                }
            }
        }

        [Test]
        public void DefaultSnapshot_BuffPool_MatchesBuffCatalog100Percent()
        {
            ConfigDataDto snapshot = DefaultConfigSnapshot.Create();
            IReadOnlyList<BuffDefinition> hardcoded = BuffCatalog.CreateDefaultPool();
            IReadOnlyList<BuffDefinition> fromSnapshot = snapshot.CreateBuffPool();

            Assert.AreEqual(hardcoded.Count, snapshot.Buffs.Count);
            Assert.AreEqual(hardcoded.Count, fromSnapshot.Count);

            for (int i = 0; i < hardcoded.Count; i++)
            {
                BuffDefinition expected = hardcoded[i];
                BuffConfigDto dto = snapshot.Buffs[i];
                BuffDefinition actual = fromSnapshot[i];

                Assert.AreEqual(expected.BuffId, dto.Id);
                Assert.AreEqual(expected.DisplayName, dto.DisplayName);
                Assert.AreEqual(expected.EffectType, dto.EffectType);
                Assert.AreEqual(expected.Value, dto.Value, 1e-12);
                Assert.AreEqual(expected.Description, dto.Description);
                Assert.AreEqual(expected.Category, dto.Category);
                Assert.AreEqual(BuffConfigDto.ResolvePositionScope(expected.EffectType), dto.PositionScope);
                Assert.AreEqual(expected.ScopeText, dto.ScopeText);
                Assert.AreEqual(expected.MaxStacks, dto.MaxStacks);
                Assert.AreEqual(expected.TriggerTag, dto.TriggerTag);
                Assert.AreEqual(expected.ParameterCap, dto.ParameterCap);

                Assert.AreEqual(expected.BuffId, actual.BuffId);
                Assert.AreEqual(expected.DisplayName, actual.DisplayName);
                Assert.AreEqual(expected.EffectType, actual.EffectType);
                Assert.AreEqual(expected.Value, actual.Value, 1e-12);
                Assert.AreEqual(expected.Description, actual.Description);
                Assert.AreEqual(expected.Category, actual.Category);
                Assert.AreEqual(expected.ScopeText, actual.ScopeText);
                Assert.AreEqual(expected.MaxStacks, actual.MaxStacks);
                Assert.AreEqual(expected.TriggerTag, actual.TriggerTag);
                Assert.AreEqual(expected.ParameterCap, actual.ParameterCap);
            }

            // 站位适用范围精确校验
            Assert.IsTrue(snapshot.TryGetBuff("buff_front_bastion", out BuffConfigDto front));
            Assert.AreEqual(BuffPositionScope.FrontRow, front.PositionScope);
            Assert.IsTrue(snapshot.TryGetBuff("buff_mid_support", out BuffConfigDto mid));
            Assert.AreEqual(BuffPositionScope.MidRow, mid.PositionScope);
            Assert.IsTrue(snapshot.TryGetBuff("buff_back_volley", out BuffConfigDto back));
            Assert.AreEqual(BuffPositionScope.BackRow, back.PositionScope);
            Assert.IsTrue(snapshot.TryGetBuff("buff_adj_def_3", out BuffConfigDto adj));
            Assert.AreEqual(BuffPositionScope.AdjacentAllies, adj.PositionScope);
            Assert.IsTrue(snapshot.TryGetBuff("buff_atk_6", out BuffConfigDto global));
            Assert.AreEqual(BuffPositionScope.AllTeam, global.PositionScope);
            Assert.IsFalse(snapshot.TryGetBuff("non_existent_buff", out _));

            // 相同种子下 BuffSystem 抽取序列 100% 一致
            var sysHardcoded = new BuffSystem(hardcoded, new SeededRandomSource(9001));
            var sysSnapshot = new BuffSystem(fromSnapshot, new SeededRandomSource(9001));
            for (int r = 0; r < 10; r++)
            {
                string[] idsA = sysHardcoded.RollChoices(3).Select(b => b.BuffId).ToArray();
                string[] idsB = sysSnapshot.RollChoices(3).Select(b => b.BuffId).ToArray();
                CollectionAssert.AreEqual(idsA, idsB);
                Assert.IsTrue(sysHardcoded.ApplyChoice(idsA[0]));
                Assert.IsTrue(sysSnapshot.ApplyChoice(idsB[0]));
            }
        }

        // ==================================================================
        // 3. 序列化 / 反序列化往返一致（内存 + 文件）
        // ==================================================================

        [Test]
        public void Serializer_RoundTrip_IndentedAndCompact_AreBitForBitConsistent()
        {
            ConfigDataDto original = DefaultConfigSnapshot.Create();

            string indentedJson = DefaultConfigSnapshot.ExportDefaultJson(indented: true);
            ConfigDataDto restoredFromIndented = ConfigDataSerializer.FromJson(indentedJson);
            string reExportedIndented = ConfigDataSerializer.ToJson(restoredFromIndented, indented: true);
            Assert.AreEqual(indentedJson, reExportedIndented, "缩进 JSON 往返必须完全一致。");

            string compactJson = ConfigDataSerializer.ToJson(original, indented: false);
            ConfigDataDto restoredFromCompact = ConfigDataSerializer.FromJson(compactJson);
            string reExportedCompact = ConfigDataSerializer.ToJson(restoredFromCompact, indented: false);
            Assert.AreEqual(compactJson, reExportedCompact, "紧凑 JSON 往返必须完全一致。");

            AssertConfigEquivalent(original, restoredFromIndented);
            AssertConfigEquivalent(original, restoredFromCompact);

            Assert.IsTrue(ConfigDataSerializer.TryFromJson(indentedJson, out ConfigDataDto tryRestored, out string error));
            Assert.AreEqual(string.Empty, error);
            AssertConfigEquivalent(original, tryRestored);
        }

        [Test]
        public void Serializer_FileExportAndLoad_RoundTrip_AndEscapedStrings_WorkCorrectly()
        {
            ConfigDataDto original = DefaultConfigSnapshot.Create();
            // 构造含引号、反斜杠、换行符的自定义描述验证转义往返
            var stage1WithSpecialChars = new StageWaveConfigDto(
                stageIndex: 1,
                stageName: "Stage \"1\" \\ Alpha",
                description: "Line1\nLine2\t\"Quoted\"",
                enemies: original.Stages[0].Enemies);
            var custom = new ConfigDataDto(
                ConfigDataDto.CurrentSchemaVersion,
                original.GridRules,
                new[] { stage1WithSpecialChars, original.Stages[1], original.Stages[2] },
                original.BossPhase,
                original.Buffs);

            string tempDir = Path.Combine(Path.GetTempPath(), "StarFormation_T09_" + Guid.NewGuid().ToString("N"));
            string tempFile = Path.Combine(tempDir, "config_snapshot.json");
            try
            {
                ConfigDataSerializer.ExportToFile(custom, tempFile, indented: true);
                Assert.IsTrue(File.Exists(tempFile));

                ConfigDataDto loaded = ConfigDataSerializer.LoadFromFile(tempFile);
                AssertConfigEquivalent(custom, loaded);
                Assert.AreEqual("Stage \"1\" \\ Alpha", loaded.Stages[0].StageName);
                Assert.AreEqual("Line1\nLine2\t\"Quoted\"", loaded.Stages[0].Description);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        // ==================================================================
        // 4. 非法配置拦截（JSON 解析、Schema、关卡站位、Boss 阈值、Buff 契约）
        // ==================================================================

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("[]")]
        [TestCase("{")]
        [TestCase("{\"schemaVersion\": 1} trailing")]
        [TestCase("{\"schemaVersion\": 1, \"schemaVersion\": 1}")]
        public void FromJson_MalformedOrInvalidRoot_ThrowsConfigValidationException(string badJson)
        {
            Assert.Throws<ConfigValidationException>(() => ConfigDataSerializer.FromJson(badJson));
            Assert.IsFalse(ConfigDataSerializer.TryFromJson(badJson, out ConfigDataDto cfg, out string error));
            Assert.IsNull(cfg);
            Assert.IsFalse(string.IsNullOrWhiteSpace(error));
        }

        [Test]
        public void FromJson_UnsupportedSchemaVersion_OrMissingSection_IsRejected()
        {
            string baseJson = DefaultConfigSnapshot.ExportDefaultJson(indented: false);

            string badVersion = baseJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":99");
            AssertValidationError(() => ConfigDataSerializer.FromJson(badVersion), "schemaVersion");

            string floatVersion = baseJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":1.5");
            AssertValidationError(() => ConfigDataSerializer.FromJson(floatVersion), "schemaVersion");

            AssertValidationError(
                () => ConfigDataSerializer.FromJson("{\"schemaVersion\":1}"),
                "gridRules");
        }

        [Test]
        public void Validation_InvalidGridRules_IsRejected()
        {
            AssertValidationError(() => new GridRuleConfigDto(0, 3, 5, 3, 0), "gridRules.rows");
            AssertValidationError(() => new GridRuleConfigDto(3, 0, 5, 3, 0), "gridRules.cols");
            AssertValidationError(() => new GridRuleConfigDto(3, 3, 0, 3, 0), "gridRules.maxDeployedUnits");
            AssertValidationError(() => new GridRuleConfigDto(3, 3, 10, 3, 0), "gridRules.maxDeployedUnits");
            AssertValidationError(() => new GridRuleConfigDto(3, 3, 5, 0, 0), "gridRules.totalStages");
            AssertValidationError(() => new GridRuleConfigDto(3, 3, 5, 3, -1), "gridRules.maxRounds");
        }

        [Test]
        public void Validation_InvalidStageAndEnemySlots_AreRejected()
        {
            ConfigDataDto valid = DefaultConfigSnapshot.Create();

            // 槽位越界（0 或 10 超出 3x3 范围）
            AssertValidationError(
                () => new EnemySpawnConfigDto("E1", RoleType.Tank, 0, 100, 10, 5, 5),
                "enemy.slotIndex");

            var outOfRangeStage = new StageWaveConfigDto(
                1, "S1", "",
                new[] { new EnemySpawnConfigDto("E_OOB", RoleType.Tank, 10, 100, 10, 5, 5) });
            AssertValidationError(
                () => new ConfigDataDto(1, valid.GridRules, new[] { outOfRangeStage, valid.Stages[1], valid.Stages[2] }, valid.BossPhase, valid.Buffs),
                "slotIndex");

            // 同关站位冲突（两名敌人占同一槽位）
            AssertValidationError(
                () => new StageWaveConfigDto(1, "S1", "", new[]
                {
                    new EnemySpawnConfigDto("E1", RoleType.Tank, 1, 100, 10, 5, 5),
                    new EnemySpawnConfigDto("E2", RoleType.DPS, 1, 100, 10, 5, 5)
                }),
                "slotIndex");

            // 同关重复 UnitId
            AssertValidationError(
                () => new StageWaveConfigDto(1, "S1", "", new[]
                {
                    new EnemySpawnConfigDto("DUP", RoleType.Tank, 1, 100, 10, 5, 5),
                    new EnemySpawnConfigDto("DUP", RoleType.DPS, 2, 100, 10, 5, 5)
                }),
                "unitId");

            // 非法属性（MaxHp <= 0 或负攻防速）
            AssertValidationError(() => new EnemySpawnConfigDto("E1", RoleType.Tank, 1, 0, 10, 5, 5), "enemy.maxHp");
            AssertValidationError(() => new EnemySpawnConfigDto("E1", RoleType.Tank, 1, 100, -1, 5, 5), "enemy.attack");
            AssertValidationError(() => new EnemySpawnConfigDto("E1", RoleType.Tank, 1, 100, 10, -1, 5), "enemy.defense");
            AssertValidationError(() => new EnemySpawnConfigDto("E1", RoleType.Tank, 1, 100, 10, 5, -1), "enemy.speed");

            // 关卡数不匹配 TotalStages
            AssertValidationError(
                () => new ConfigDataDto(1, valid.GridRules, new[] { valid.Stages[0], valid.Stages[1] }, valid.BossPhase, valid.Buffs),
                "stages");

            // JSON 中非法 RoleType 枚举名
            string badRoleJson = DefaultConfigSnapshot.ExportDefaultJson(false).Replace("\"roleType\":\"Tank\"", "\"roleType\":\"Wizard\"");
            AssertValidationError(() => ConfigDataSerializer.FromJson(badRoleJson), "roleType");
        }

        [Test]
        public void Validation_InvalidBossPhaseConfig_IsRejected()
        {
            ConfigDataDto valid = DefaultConfigSnapshot.Create();

            AssertValidationError(() => new BossPhaseConfigDto("", 0.66, 0.33, true, 1, 0.05), "bossPhase.bossUnitId");
            AssertValidationError(() => new BossPhaseConfigDto("B", 1.0, 0.33, true, 1, 0.05), "bossPhase.phase1MinHpRatio");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.0, 0.33, true, 1, 0.05), "bossPhase.phase1MinHpRatio");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.66, 0.0, true, 1, 0.05), "bossPhase.phase2MinHpRatio");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.33, 0.66, true, 1, 0.05), "bossPhase.phase2MinHpRatio");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.50, 0.50, true, 1, 0.05), "bossPhase.phase2MinHpRatio");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.66, 0.33, true, 0, 0.05), "bossPhase.overloadStacksPerRound");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.66, 0.33, true, 1, 0.0), "bossPhase.overloadDamageRatioPerStack");
            AssertValidationError(() => new BossPhaseConfigDto("B", 0.66, 0.33, true, 1, 1.5), "bossPhase.overloadDamageRatioPerStack");

            // BossUnitId 与关卡内 isBoss 敌人不匹配
            var mismatchedBoss = new BossPhaseConfigDto("OTHER_BOSS", 0.66, 0.33, true, 1, 0.05);
            AssertValidationError(
                () => new ConfigDataDto(1, valid.GridRules, valid.Stages, mismatchedBoss, valid.Buffs),
                "unitId");
        }

        [Test]
        public void Validation_InvalidBuffConfig_IsRejected()
        {
            ConfigDataDto valid = DefaultConfigSnapshot.Create();

            // 站位范围与 EffectType 语义冲突（如前排壁垒配成 BackRow）
            AssertValidationError(
                () => new BuffConfigDto(
                    "bad_scope", "错位", BuffEffectType.FrontRowDefenseFlat, 6, "desc",
                    BuffCategory.FormationSynergy, BuffPositionScope.BackRow, "后排 7/8/9", 3),
                "positionScope");

            // 非法数值、负 MaxStacks、负 ParameterCap
            AssertValidationError(
                () => new BuffConfigDto(
                    "bad_nan", "NaN", BuffEffectType.GlobalAttackFlat, double.NaN, "desc",
                    BuffCategory.BaseStat, BuffPositionScope.AllTeam, "全队", 3),
                "value");
            AssertValidationError(
                () => new BuffConfigDto(
                    "bad_stacks", "负层", BuffEffectType.GlobalAttackFlat, 5, "desc",
                    BuffCategory.BaseStat, BuffPositionScope.AllTeam, "全队", -1),
                "maxStacks");
            AssertValidationError(
                () => new BuffConfigDto(
                    "bad_cap", "负上限", BuffEffectType.BattleFervorPerHit, 2, "desc",
                    BuffCategory.ArmorBreakFervor, BuffPositionScope.AllTeam, "全队", 2, "战意", -1),
                "parameterCap");

            // 重复 Buff Id
            var dupBuffs = new List<BuffConfigDto>(valid.Buffs) { valid.Buffs[0] };
            AssertValidationError(
                () => new ConfigDataDto(1, valid.GridRules, valid.Stages, valid.BossPhase, dupBuffs),
                "id");

            // JSON 中数字字符串伪造枚举值被拦截
            string numericEnumJson = DefaultConfigSnapshot.ExportDefaultJson(false)
                .Replace("\"positionScope\":\"FrontRow\"", "\"positionScope\":\"2\"");
            AssertValidationError(() => ConfigDataSerializer.FromJson(numericEnumJson), "positionScope");

            // 不存在的文件路径拦截
            AssertValidationError(
                () => ConfigDataSerializer.LoadFromFile(Path.Combine(Path.GetTempPath(), "definitely_missing_t09_config.json")),
                "filePath");
        }

        [Test]
        public void BossPhaseController_CustomBossPhaseConfig_AppliesCustomThresholdsAndOverload()
        {
            var customBossCfg = new BossPhaseConfigDto(
                bossUnitId: "CUSTOM_BOSS",
                phase1MinHpRatio: 0.75,
                phase2MinHpRatio: 0.25,
                phase2DodgeOnEvenRounds: false,
                overloadStacksPerRound: 2,
                overloadDamageRatioPerStack: 0.10);

            CharacterBase boss = CreateUnit("CUSTOM_BOSS", TeamSide.Enemy, 5, 100, 75);
            var controller = new BossPhaseController(boss, customBossCfg);

            // 75/100 == 0.75 不大于 0.75 -> 直接进入 Phase2
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
            Assert.IsFalse(controller.IsPhaseShiftDodgeActive(2), "配置关闭偶数回合闪避时应返回 false。");

            // 降血至 25 -> 进入 Phase3，每回合叠 2 层，每层 10%
            boss.TakeDamage(50);
            Assert.AreEqual(BossPhase.Phase3, controller.EvaluatePhase());
            Assert.AreEqual(2, controller.AdvanceOverloadStack());

            CharacterBase target = CreateUnit("P1", TeamSide.Player, 1, 100, 100);
            Assert.AreEqual(20, controller.ComputeOverloadTickDamage(target));
        }

        // ==================================================================
        // 辅助断言
        // ==================================================================

        private static CharacterBase CreateUnit(string id, TeamSide side, int slot, int maxHp, int currentHp)
        {
            var unit = new CharacterBase(
                RoleType.Balanced,
                side,
                slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: 10,
                defenseOverride: 5,
                speedOverride: 10);
            if (currentHp < maxHp)
            {
                unit.TakeDamage(maxHp - currentHp);
            }

            return unit;
        }

        private static void AssertEnemy(
            EnemySpawnConfigDto enemy,
            string expectedId,
            RoleType expectedRole,
            int expectedSlot,
            int expectedCol,
            int expectedRow,
            int expectedHp,
            int expectedAtk,
            int expectedDef,
            int expectedSpd,
            bool expectedBoss)
        {
            Assert.AreEqual(expectedId, enemy.UnitId);
            Assert.AreEqual(expectedRole, enemy.RoleType);
            Assert.AreEqual(expectedSlot, enemy.SlotIndex);
            GridCoord coord = enemy.GetGridCoord();
            Assert.AreEqual(expectedCol, coord.Col, enemy.UnitId + " Col mismatch");
            Assert.AreEqual(expectedRow, coord.Row, enemy.UnitId + " Row mismatch");
            Assert.AreEqual(expectedHp, enemy.MaxHp);
            Assert.AreEqual(expectedAtk, enemy.Attack);
            Assert.AreEqual(expectedDef, enemy.Defense);
            Assert.AreEqual(expectedSpd, enemy.Speed);
            Assert.AreEqual(expectedBoss, enemy.IsBoss);
        }

        private static void AssertConfigEquivalent(ConfigDataDto expected, ConfigDataDto actual)
        {
            Assert.AreEqual(expected.SchemaVersion, actual.SchemaVersion);
            Assert.AreEqual(expected.GridRules.Rows, actual.GridRules.Rows);
            Assert.AreEqual(expected.GridRules.Cols, actual.GridRules.Cols);
            Assert.AreEqual(expected.GridRules.MaxDeployedUnits, actual.GridRules.MaxDeployedUnits);
            Assert.AreEqual(expected.GridRules.TotalStages, actual.GridRules.TotalStages);
            Assert.AreEqual(expected.GridRules.MaxRounds, actual.GridRules.MaxRounds);

            Assert.AreEqual(expected.Stages.Count, actual.Stages.Count);
            for (int i = 0; i < expected.Stages.Count; i++)
            {
                StageWaveConfigDto es = expected.Stages[i];
                StageWaveConfigDto ac = actual.Stages[i];
                Assert.AreEqual(es.StageIndex, ac.StageIndex);
                Assert.AreEqual(es.StageName, ac.StageName);
                Assert.AreEqual(es.Description, ac.Description);
                Assert.AreEqual(es.Enemies.Count, ac.Enemies.Count);
                for (int j = 0; j < es.Enemies.Count; j++)
                {
                    EnemySpawnConfigDto ee = es.Enemies[j];
                    EnemySpawnConfigDto ae = ac.Enemies[j];
                    Assert.AreEqual(ee.UnitId, ae.UnitId);
                    Assert.AreEqual(ee.RoleType, ae.RoleType);
                    Assert.AreEqual(ee.SlotIndex, ae.SlotIndex);
                    Assert.AreEqual(ee.MaxHp, ae.MaxHp);
                    Assert.AreEqual(ee.Attack, ae.Attack);
                    Assert.AreEqual(ee.Defense, ae.Defense);
                    Assert.AreEqual(ee.Speed, ae.Speed);
                    Assert.AreEqual(ee.IsBoss, ae.IsBoss);
                }
            }

            Assert.AreEqual(expected.BossPhase.BossUnitId, actual.BossPhase.BossUnitId);
            Assert.AreEqual(expected.BossPhase.Phase1MinHpRatio, actual.BossPhase.Phase1MinHpRatio, 1e-12);
            Assert.AreEqual(expected.BossPhase.Phase2MinHpRatio, actual.BossPhase.Phase2MinHpRatio, 1e-12);
            Assert.AreEqual(expected.BossPhase.Phase2DodgeOnEvenRounds, actual.BossPhase.Phase2DodgeOnEvenRounds);
            Assert.AreEqual(expected.BossPhase.OverloadStacksPerRound, actual.BossPhase.OverloadStacksPerRound);
            Assert.AreEqual(expected.BossPhase.OverloadDamageRatioPerStack, actual.BossPhase.OverloadDamageRatioPerStack, 1e-12);

            Assert.AreEqual(expected.Buffs.Count, actual.Buffs.Count);
            for (int i = 0; i < expected.Buffs.Count; i++)
            {
                BuffConfigDto eb = expected.Buffs[i];
                BuffConfigDto ab = actual.Buffs[i];
                Assert.AreEqual(eb.Id, ab.Id);
                Assert.AreEqual(eb.DisplayName, ab.DisplayName);
                Assert.AreEqual(eb.EffectType, ab.EffectType);
                Assert.AreEqual(eb.Value, ab.Value, 1e-12);
                Assert.AreEqual(eb.Description, ab.Description);
                Assert.AreEqual(eb.Category, ab.Category);
                Assert.AreEqual(eb.PositionScope, ab.PositionScope);
                Assert.AreEqual(eb.ScopeText, ab.ScopeText);
                Assert.AreEqual(eb.MaxStacks, ab.MaxStacks);
                Assert.AreEqual(eb.TriggerTag, ab.TriggerTag);
                Assert.AreEqual(eb.ParameterCap, ab.ParameterCap);
            }
        }

        private static void AssertValidationError(TestDelegate action, string expectedPathSubstring)
        {
            ConfigValidationException ex = Assert.Throws<ConfigValidationException>(action);
            Assert.IsTrue(
                ex.FieldPath.IndexOf(expectedPathSubstring, StringComparison.OrdinalIgnoreCase) >= 0
                || ex.Message.IndexOf(expectedPathSubstring, StringComparison.OrdinalIgnoreCase) >= 0,
                $"Expected error path/message to contain '{expectedPathSubstring}', actual FieldPath='{ex.FieldPath}', Message='{ex.Message}'.");
        }
    }
}
