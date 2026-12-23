using System.Collections.Generic;
using StarGrid.Core.Buff;

namespace StarGrid.Core.Config
{
    /// <summary>
    /// 默认关卡/Boss/Buff 只读配置快照工厂：
    /// 与现有 GameConfig.Default、GameSessionPresenter 3 关波次、BossPhaseController 阈值与 BuffCatalog.CreateDefaultPool() 100% 等价。
    /// </summary>
    public static class DefaultConfigSnapshot
    {
        public const string DefaultBossUnitId = "BOSS_九重齿轮主脑";
        public const double DefaultPhase1MinHpRatio = 0.66;
        public const double DefaultPhase2MinHpRatio = 0.33;
        public const bool DefaultPhase2DodgeOnEvenRounds = true;
        public const int DefaultOverloadStacksPerRound = 1;
        public const double DefaultOverloadDamageRatioPerStack = 0.05;

        /// <summary>创建与当前硬编码基准 100% 等价的只读配置快照。</summary>
        public static ConfigDataDto Create()
        {
            var gridRules = new GridRuleConfigDto(
                rows: GameConfig.DefaultRows,
                cols: GameConfig.DefaultCols,
                maxDeployedUnits: GameConfig.DefaultMaxDeployedUnits,
                totalStages: GameConfig.DefaultTotalStages,
                maxRounds: GameConfig.DefaultMaxRounds);

            var stages = CreateDefaultStages();
            var bossPhase = CreateDefaultBossPhase();
            var buffs = CreateDefaultBuffs();

            return new ConfigDataDto(
                schemaVersion: ConfigDataDto.CurrentSchemaVersion,
                gridRules: gridRules,
                stages: stages,
                bossPhase: bossPhase,
                buffs: buffs);
        }

        /// <summary>导出默认只读配置快照为确定性 JSON 文本。</summary>
        public static string ExportDefaultJson(bool indented = true)
        {
            return ConfigDataSerializer.ToJson(Create(), indented);
        }

        private static IReadOnlyList<StageWaveConfigDto> CreateDefaultStages()
        {
            var stage1 = new StageWaveConfigDto(
                stageIndex: 1,
                stageName: "第 1 关：前哨巡逻队",
                description: "前排双近战与中排射手组成的巡逻编队。",
                enemies: new[]
                {
                    new EnemySpawnConfigDto("S1_铁盾哨兵", RoleType.Tank, slotIndex: 1, maxHp: 145, attack: 20, defense: 12, speed: 8),
                    new EnemySpawnConfigDto("S1_齿轮步兵", RoleType.Balanced, slotIndex: 2, maxHp: 120, attack: 22, defense: 10, speed: 10),
                    new EnemySpawnConfigDto("S1_星火射手", RoleType.DPS, slotIndex: 4, maxHp: 95, attack: 28, defense: 6, speed: 12)
                });

            var stage2 = new StageWaveConfigDto(
                stageIndex: 2,
                stageName: "第 2 关：重甲护卫阵",
                description: "前排双坦克、中排裂隙炮手与后排高速斥候协同作战。",
                enemies: new[]
                {
                    new EnemySpawnConfigDto("S2_重甲卫士A", RoleType.Tank, slotIndex: 1, maxHp: 175, attack: 22, defense: 15, speed: 9),
                    new EnemySpawnConfigDto("S2_重甲卫士B", RoleType.Tank, slotIndex: 3, maxHp: 175, attack: 22, defense: 15, speed: 9),
                    new EnemySpawnConfigDto("S2_裂隙炮手", RoleType.DPS, slotIndex: 5, maxHp: 115, attack: 34, defense: 8, speed: 13),
                    new EnemySpawnConfigDto("S2_脉冲斥候", RoleType.Speedster, slotIndex: 8, maxHp: 100, attack: 25, defense: 7, speed: 20)
                });

            var stage3 = new StageWaveConfigDto(
                stageIndex: 3,
                stageName: "第 3 关：Boss 九重齿轮主脑",
                description: "前排双护盾掩护中排三阶段 Boss【九重齿轮主脑】。",
                enemies: new[]
                {
                    new EnemySpawnConfigDto("S3_核心护盾A", RoleType.Tank, slotIndex: 1, maxHp: 165, attack: 21, defense: 14, speed: 9),
                    new EnemySpawnConfigDto("S3_核心护盾B", RoleType.Tank, slotIndex: 3, maxHp: 165, attack: 21, defense: 14, speed: 9),
                    new EnemySpawnConfigDto(DefaultBossUnitId, RoleType.Balanced, slotIndex: 5, maxHp: 460, attack: 34, defense: 14, speed: 15, isBoss: true)
                });

            return new[] { stage1, stage2, stage3 };
        }

        private static BossPhaseConfigDto CreateDefaultBossPhase()
        {
            return new BossPhaseConfigDto(
                bossUnitId: DefaultBossUnitId,
                phase1MinHpRatio: DefaultPhase1MinHpRatio,
                phase2MinHpRatio: DefaultPhase2MinHpRatio,
                phase2DodgeOnEvenRounds: DefaultPhase2DodgeOnEvenRounds,
                overloadStacksPerRound: DefaultOverloadStacksPerRound,
                overloadDamageRatioPerStack: DefaultOverloadDamageRatioPerStack);
        }

        private static IReadOnlyList<BuffConfigDto> CreateDefaultBuffs()
        {
            IReadOnlyList<BuffDefinition> catalog = BuffCatalog.CreateDefaultPool();
            var list = new List<BuffConfigDto>(catalog.Count);
            for (int i = 0; i < catalog.Count; i++)
            {
                list.Add(BuffConfigDto.FromBuffDefinition(catalog[i]));
            }

            return list;
        }
    }
}
