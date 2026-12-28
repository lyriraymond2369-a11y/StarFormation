using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Config;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 只读 Boss 三阶段配置档定义（不可变值对象，零 UnityEngine 依赖）。
    /// 对应战斗房间 <c>combat.bossPhaseProfileId</c>，内含可直接传入 <see cref="BossPhaseController"/> 的 <see cref="BossPhaseConfigDto"/>。
    /// </summary>
    public sealed class BossPhaseProfileDefinition
    {
        private readonly string _profileId;
        private readonly string _displayName;
        private readonly string _description;
        private readonly BossPhaseConfigDto _phaseConfig;

        /// <summary>Boss 阶段配置档全局唯一 ID（如 BOSS_PROFILE_NINE_GEAR_OVERMIND）。</summary>
        public string ProfileId => _profileId;

        /// <summary>配置档中文显示名称。</summary>
        public string DisplayName => _displayName;

        /// <summary>配置档说明文案。</summary>
        public string Description => _description;

        /// <summary>三阶段血量阈值与过载参数 DTO（可直接传入 BossPhaseController）。</summary>
        public BossPhaseConfigDto PhaseConfig => _phaseConfig;

        public BossPhaseProfileDefinition(
            string profileId,
            string displayName,
            string description,
            BossPhaseConfigDto phaseConfig)
        {
            if (profileId == null)
            {
                throw new ArgumentNullException(nameof(profileId));
            }

            if (string.IsNullOrWhiteSpace(profileId))
            {
                throw new ArgumentException("ProfileId cannot be empty or whitespace.", nameof(profileId));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (phaseConfig == null)
            {
                throw new ArgumentNullException(nameof(phaseConfig));
            }

            _profileId = profileId.Trim();
            _displayName = displayName.Trim();
            _description = string.IsNullOrWhiteSpace(description) ? string.Empty : description.Trim();
            _phaseConfig = phaseConfig;
        }
    }

    /// <summary>
    /// 只读 Boss 阶段配置档目录（按 <c>profileId</c> 唯一索引，零 UnityEngine 依赖）。
    /// 支持外部 JSON 注入与回退内置默认配置档（含 <see cref="DefaultNineGearOvermindProfileId"/>）。
    /// </summary>
    public sealed class BossPhaseProfileCatalog
    {
        /// <summary>内置默认九重齿轮主脑配置档 ID（与 ROOM_BOSS_S3_九重齿轮主脑.json 精确对应）。</summary>
        public const string DefaultNineGearOvermindProfileId = "BOSS_PROFILE_NINE_GEAR_OVERMIND";

        private sealed class InjectedDefaultHolder
        {
            public BossPhaseProfileCatalog Catalog;
        }

        private static readonly object DefaultLock = new object();
        private static readonly BossPhaseProfileCatalog DefaultInstance = CreateDefault();
        private static readonly InjectedDefaultHolder Injection = new InjectedDefaultHolder();

        private readonly IReadOnlyList<BossPhaseProfileDefinition> _profiles;
        private readonly IReadOnlyDictionary<string, BossPhaseProfileDefinition> _byId;

        /// <summary>默认只读 Boss 阶段配置档目录单例（优先返回已注入的外部 JSON 目录，否则回退内置默认档）。</summary>
        public static BossPhaseProfileCatalog Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return Injection.Catalog ?? DefaultInstance;
                }
            }
        }

        /// <summary>是否存在外部注入的默认 Boss 阶段配置档目录。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return Injection.Catalog != null;
                }
            }
        }

        /// <summary>注入外部 Boss 阶段配置档目录（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(BossPhaseProfileCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            lock (DefaultLock)
            {
                Injection.Catalog = catalog;
            }
        }

        /// <summary>清除外部注入默认目录，回退内置默认档（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                Injection.Catalog = null;
            }
        }

        /// <summary>目录中全部 Boss 阶段配置档（只读）。</summary>
        public IReadOnlyList<BossPhaseProfileDefinition> All => _profiles;

        /// <summary>已登记配置档总数。</summary>
        public int Count => _profiles.Count;

        public BossPhaseProfileCatalog(IReadOnlyList<BossPhaseProfileDefinition> profiles)
        {
            if (profiles == null)
            {
                throw new ArgumentNullException(nameof(profiles));
            }

            var list = new List<BossPhaseProfileDefinition>(profiles.Count);
            var byId = new Dictionary<string, BossPhaseProfileDefinition>(profiles.Count, StringComparer.Ordinal);

            for (int i = 0; i < profiles.Count; i++)
            {
                BossPhaseProfileDefinition profile = profiles[i];
                if (profile == null)
                {
                    throw new ArgumentException(
                        "BossPhaseProfileCatalog cannot contain null BossPhaseProfileDefinition.",
                        nameof(profiles));
                }

                if (byId.ContainsKey(profile.ProfileId))
                {
                    throw new ArgumentException(
                        $"Duplicate ProfileId '{profile.ProfileId}' in BossPhaseProfileCatalog.",
                        nameof(profiles));
                }

                list.Add(profile);
                byId.Add(profile.ProfileId, profile);
            }

            _profiles = Array.AsReadOnly(list.ToArray());
            _byId = new ReadOnlyDictionary<string, BossPhaseProfileDefinition>(byId);
        }

        /// <summary>按 <paramref name="profileId"/> 精确查询 Boss 阶段配置档。</summary>
        public bool TryGetById(string profileId, out BossPhaseProfileDefinition profile)
        {
            if (string.IsNullOrWhiteSpace(profileId))
            {
                profile = null;
                return false;
            }

            return _byId.TryGetValue(profileId.Trim(), out profile);
        }

        /// <summary>创建内置默认 Boss 阶段配置档目录（含九重齿轮主脑标准三阶段参数，与 DefaultConfigSnapshot 一致）。</summary>
        public static BossPhaseProfileCatalog CreateDefault()
        {
            var overmindConfig = new BossPhaseConfigDto(
                bossUnitId: DefaultConfigSnapshot.DefaultBossUnitId,
                phase1MinHpRatio: DefaultConfigSnapshot.DefaultPhase1MinHpRatio,
                phase2MinHpRatio: DefaultConfigSnapshot.DefaultPhase2MinHpRatio,
                phase2DodgeOnEvenRounds: DefaultConfigSnapshot.DefaultPhase2DodgeOnEvenRounds,
                overloadStacksPerRound: DefaultConfigSnapshot.DefaultOverloadStacksPerRound,
                overloadDamageRatioPerStack: DefaultConfigSnapshot.DefaultOverloadDamageRatioPerStack,
                transitionMode: BossPhaseTransitionMode.DeathReviveCount);

            var overmindProfile = new BossPhaseProfileDefinition(
                profileId: DefaultNineGearOvermindProfileId,
                displayName: "九重齿轮主脑（三阶段）",
                description: "九重齿轮主脑重做三阶段配置档（按死亡复生次数切换）：开战拥有 2 层【死亡复生-100】；P1 初始获得【集中-全体】，第 1 次死亡复生后切入 P2 清除【集中-全体】并获得【战役激增-100】，第 2 次死亡复生后切入 P3 每次造成伤害后获得【伤害提升-15】与【战役激增-50】。",
                phaseConfig: overmindConfig);

            return new BossPhaseProfileCatalog(new[] { overmindProfile });
        }
    }
}
