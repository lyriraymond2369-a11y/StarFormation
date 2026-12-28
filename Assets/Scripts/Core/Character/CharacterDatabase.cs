using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 角色数据库内存实现（不可变、线程安全只读快照，零 UnityEngine 依赖）：
    /// 支持由 <see cref="CharacterProfileDto"/> 集合或外部 JSON 文本构建，并作为
    /// <see cref="CharacterTemplateCatalog"/> 与 <see cref="CharacterProfileCatalog"/> 的可注入底层数据源。
    /// </summary>
    public sealed class CharacterDatabase : ICharacterDatabase
    {
        private static readonly object DefaultLock = new object();
        private static ICharacterDatabase _injectedDefault;
        private static ICharacterDatabase _injectedTemplateDatabase;
        private static Lazy<CharacterTemplateCatalog> _injectedTemplateCatalog;
        private static ICharacterDatabase _injectedProfileDatabase;
        private static Lazy<CharacterProfileCatalog> _injectedProfileCatalog;
        private static readonly Lazy<CharacterDatabase> _builtInDefault =
            new Lazy<CharacterDatabase>(CreateBuiltInDefault);

        private readonly IReadOnlyList<CharacterDefinition> _allDefinitions;
        private readonly IReadOnlyList<CharacterDefinition> _playerDefinitions;
        private readonly IReadOnlyList<CharacterProfileDto> _allDtos;
        private readonly IReadOnlyDictionary<string, CharacterDefinition> _byUnitId;
        private readonly IReadOnlyDictionary<string, CharacterProfileDto> _dtoByUnitId;
        private readonly IReadOnlyList<string> _playerRosterUnitIds;

        /// <summary>当前生效的默认角色数据库（优先返回已注入数据库，否则回退到内置默认 18 角色快照）。</summary>
        public static ICharacterDatabase Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault ?? _builtInDefault.Value;
                }
            }
        }

        /// <summary>是否存在外部注入的默认数据库。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault != null;
                }
            }
        }

        /// <summary>注入外部角色数据库（如 Unity Resources JSON 加载结果），并同步刷新目录默认入口。</summary>
        public static void SetDefault(ICharacterDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            lock (DefaultLock)
            {
                _injectedDefault = database;
                _injectedTemplateDatabase = database;
                _injectedTemplateCatalog = new Lazy<CharacterTemplateCatalog>(() => CharacterTemplateCatalog.FromDatabase(database));
                _injectedProfileDatabase = database;
                _injectedProfileCatalog = new Lazy<CharacterProfileCatalog>(() => CharacterProfileCatalog.FromDatabase(database));
            }
        }

        /// <summary>清除外部注入并恢复内置默认数据源（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                _injectedDefault = null;
                _injectedTemplateDatabase = null;
                _injectedTemplateCatalog = null;
                _injectedProfileDatabase = null;
                _injectedProfileCatalog = null;
            }
        }

        internal static void ConfigureTemplateCatalog(ICharacterDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            lock (DefaultLock)
            {
                _injectedTemplateDatabase = database;
                _injectedTemplateCatalog = new Lazy<CharacterTemplateCatalog>(() => CharacterTemplateCatalog.FromDatabase(database));
            }
        }

        internal static void ResetTemplateCatalog()
        {
            lock (DefaultLock)
            {
                _injectedTemplateDatabase = null;
                _injectedTemplateCatalog = null;
            }
        }

        internal static ICharacterDatabase GetInjectedTemplateDatabase()
        {
            lock (DefaultLock)
            {
                return _injectedTemplateDatabase;
            }
        }

        internal static CharacterTemplateCatalog GetInjectedTemplateCatalog()
        {
            Lazy<CharacterTemplateCatalog> lazy;
            lock (DefaultLock)
            {
                lazy = _injectedTemplateCatalog;
            }

            return lazy != null ? lazy.Value : null;
        }

        internal static void ConfigureProfileCatalog(ICharacterDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            lock (DefaultLock)
            {
                _injectedProfileDatabase = database;
                _injectedProfileCatalog = new Lazy<CharacterProfileCatalog>(() => CharacterProfileCatalog.FromDatabase(database));
            }
        }

        internal static void ResetProfileCatalog()
        {
            lock (DefaultLock)
            {
                _injectedProfileDatabase = null;
                _injectedProfileCatalog = null;
            }
        }

        internal static ICharacterDatabase GetInjectedProfileDatabase()
        {
            lock (DefaultLock)
            {
                return _injectedProfileDatabase;
            }
        }

        internal static CharacterProfileCatalog GetInjectedProfileCatalog()
        {
            Lazy<CharacterProfileCatalog> lazy;
            lock (DefaultLock)
            {
                lazy = _injectedProfileCatalog;
            }

            return lazy != null ? lazy.Value : null;
        }

        /// <inheritdoc />
        public int Count => _allDefinitions.Count;

        /// <summary>我方可用角色池数量。</summary>
        public int PlayerRosterCount => _playerDefinitions.Count;

        /// <summary>全部原始 DTO 快照（只读，保持注册顺序）。</summary>
        public IReadOnlyList<CharacterProfileDto> AllDtos => _allDtos;

        /// <summary>我方可用角色池的 UnitId 列表（只读，保持注册顺序）。</summary>
        public IReadOnlyList<string> PlayerRosterUnitIds => _playerRosterUnitIds;

        public CharacterDatabase(IReadOnlyList<CharacterProfileDto> entries)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var allDefs = new List<CharacterDefinition>(entries.Count);
            var playerDefs = new List<CharacterDefinition>();
            var allDtos = new List<CharacterProfileDto>(entries.Count);
            var playerIds = new List<string>();
            var byId = new Dictionary<string, CharacterDefinition>(entries.Count, StringComparer.Ordinal);
            var dtoById = new Dictionary<string, CharacterProfileDto>(entries.Count, StringComparer.Ordinal);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < entries.Count; i++)
            {
                CharacterProfileDto dto = entries[i];
                if (dto == null)
                {
                    throw new ArgumentException("CharacterDatabase cannot contain null CharacterProfileDto.", nameof(entries));
                }

                CharacterDefinition def = dto.ToCharacterDefinition();

                if (byId.ContainsKey(def.UnitId))
                {
                    throw new ArgumentException($"Duplicate UnitId '{def.UnitId}' in CharacterDatabase.", nameof(entries));
                }

                if (!seenNames.Add(def.DisplayName))
                {
                    throw new ArgumentException($"Duplicate DisplayName '{def.DisplayName}' in CharacterDatabase.", nameof(entries));
                }

                allDefs.Add(def);
                allDtos.Add(dto);
                byId.Add(def.UnitId, def);
                dtoById.Add(def.UnitId, dto);

                if (dto.IsPlayerRoster)
                {
                    playerDefs.Add(def);
                    playerIds.Add(def.UnitId);
                }
            }

            _allDefinitions = allDefs.Count == 0 ? Array.Empty<CharacterDefinition>() : Array.AsReadOnly(allDefs.ToArray());
            _playerDefinitions = playerDefs.Count == 0 ? Array.Empty<CharacterDefinition>() : Array.AsReadOnly(playerDefs.ToArray());
            _allDtos = allDtos.Count == 0 ? Array.Empty<CharacterProfileDto>() : Array.AsReadOnly(allDtos.ToArray());
            _playerRosterUnitIds = playerIds.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(playerIds.ToArray());
            _byUnitId = new ReadOnlyDictionary<string, CharacterDefinition>(byId);
            _dtoByUnitId = new ReadOnlyDictionary<string, CharacterProfileDto>(dtoById);
        }

        /// <inheritdoc />
        public bool Contains(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            return _byUnitId.ContainsKey(unitId.Trim());
        }

        /// <inheritdoc />
        public CharacterDefinition GetById(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            return _byUnitId.TryGetValue(unitId.Trim(), out CharacterDefinition definition)
                ? definition
                : null;
        }

        /// <summary>按 UnitId 精确查询角色定义。</summary>
        public bool TryGetById(string unitId, out CharacterDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                definition = null;
                return false;
            }

            return _byUnitId.TryGetValue(unitId.Trim(), out definition);
        }

        /// <summary>按 UnitId 精确查询原始 DTO；未找到时返回 null。</summary>
        public CharacterProfileDto GetDtoById(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            return _dtoByUnitId.TryGetValue(unitId.Trim(), out CharacterProfileDto dto)
                ? dto
                : null;
        }

        /// <inheritdoc />
        public IReadOnlyList<CharacterDefinition> GetAll()
        {
            return _allDefinitions;
        }

        /// <summary>返回我方可用角色池的全部 <see cref="CharacterDefinition"/>（只读）。</summary>
        public IReadOnlyList<CharacterDefinition> GetPlayerDefinitions()
        {
            return _playerDefinitions;
        }

        /// <inheritdoc />
        public IReadOnlyList<UnitTemplate> GetTemplates()
        {
            if (_playerDefinitions.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var templates = new UnitTemplate[_playerDefinitions.Count];
            for (int i = 0; i < _playerDefinitions.Count; i++)
            {
                templates[i] = _playerDefinitions[i].ToUnitTemplate();
            }

            return Array.AsReadOnly(templates);
        }

        /// <inheritdoc />
        public IReadOnlyList<UnitTemplate> GetByRarity(RarityTier tier)
        {
            RarityTierUtility.Validate(tier, nameof(tier));

            var matched = new List<UnitTemplate>();
            for (int i = 0; i < _playerDefinitions.Count; i++)
            {
                if (_playerDefinitions[i].Rarity == tier)
                {
                    matched.Add(_playerDefinitions[i].ToUnitTemplate());
                }
            }

            return matched.Count == 0 ? Array.Empty<UnitTemplate>() : Array.AsReadOnly(matched.ToArray());
        }

        /// <summary>将全部角色投影为 UnitId -> <see cref="CharacterProfile"/> 只读字典。</summary>
        public IReadOnlyDictionary<string, CharacterProfile> CreateProfileMap()
        {
            var map = new Dictionary<string, CharacterProfile>(_allDefinitions.Count, StringComparer.Ordinal);
            for (int i = 0; i < _allDefinitions.Count; i++)
            {
                CharacterDefinition def = _allDefinitions[i];
                map.Add(def.UnitId, def.ToCharacterProfile());
            }

            return new ReadOnlyDictionary<string, CharacterProfile>(map);
        }

        /// <summary>
        /// 构建内置默认 18 角色数据库（8 名我方角色 + 10 名 Stage 1–3 敌方/Boss），
        /// 与既有硬编码目录 100% 等价，供未注入外部 JSON 时无缝兜底。
        /// </summary>
        public static CharacterDatabase CreateBuiltInDefault()
        {
            IReadOnlyList<CharacterDefinition> playerDefs = CharacterTemplateCatalog.CreateBuiltInDefinitions();
            IReadOnlyDictionary<string, CharacterProfile> enemyProfiles = CharacterProfileCatalog.CreateBuiltInEnemyProfiles();

            // 从 DefaultConfigSnapshot 提取敌方基础四维与职业，确保敌方 DTO 数值与关卡配置单一事实源一致
            var enemySpawnMap = new Dictionary<string, EnemySpawnConfigDto>(StringComparer.Ordinal);
            ConfigDataDto configSnapshot = DefaultConfigSnapshot.Create();
            for (int s = 0; s < configSnapshot.Stages.Count; s++)
            {
                IReadOnlyList<EnemySpawnConfigDto> enemies = configSnapshot.Stages[s].Enemies;
                for (int e = 0; e < enemies.Count; e++)
                {
                    EnemySpawnConfigDto spawn = enemies[e];
                    if (!enemySpawnMap.ContainsKey(spawn.UnitId))
                    {
                        enemySpawnMap.Add(spawn.UnitId, spawn);
                    }
                }
            }

            var dtos = new List<CharacterProfileDto>(playerDefs.Count + enemyProfiles.Count);
            for (int i = 0; i < playerDefs.Count; i++)
            {
                dtos.Add(CharacterProfileDto.FromCharacterDefinition(
                    playerDefs[i],
                    teamSide: TeamSide.Player,
                    isPlayerRoster: true));
            }

            foreach (KeyValuePair<string, CharacterProfile> entry in enemyProfiles)
            {
                string unitId = entry.Key;
                CharacterProfile profile = entry.Value;

                RoleType roleType = RoleType.Balanced;
                int maxHp = 100;
                int attack = 20;
                int defense = 10;
                int speed = 10;

                if (enemySpawnMap.TryGetValue(unitId, out EnemySpawnConfigDto spawn))
                {
                    roleType = spawn.RoleType;
                    maxHp = spawn.MaxHp;
                    attack = spawn.Attack;
                    defense = spawn.Defense;
                    speed = spawn.Speed;
                }
                else if (StringComparer.Ordinal.Equals(unitId, "S3_破碎的齿轮"))
                {
                    roleType = RoleType.Tank;
                    maxHp = 165;
                    attack = 20;
                    defense = 11;
                    speed = 9;
                }
                else if (StringComparer.Ordinal.Equals(unitId, "S3_生锈的齿轮"))
                {
                    roleType = RoleType.Tank;
                    maxHp = 170;
                    attack = 19;
                    defense = 12;
                    speed = 9;
                }
                else if (StringComparer.Ordinal.Equals(unitId, "S3_完整的齿轮"))
                {
                    roleType = RoleType.Balanced;
                    maxHp = 155;
                    attack = 22;
                    defense = 10;
                    speed = 11;
                }

                string defaultPassiveName = CharacterDefinition.GetDefaultRolePassiveName(roleType);
                string defaultRoleLayer = CharacterDefinition.GetDefaultRolePassiveLayerText(roleType);

                string dtoPassiveName = StringComparer.Ordinal.Equals(profile.PassiveName, defaultPassiveName)
                    ? null
                    : profile.PassiveName;
                string dtoRoleLayer = StringComparer.Ordinal.Equals(profile.PassiveRoleLayer, defaultRoleLayer)
                    ? null
                    : profile.PassiveRoleLayer;

                CustomKeywordDto[] customKeywords = null;
                if (profile.CustomKeywords.Count > 0)
                {
                    customKeywords = new CustomKeywordDto[profile.CustomKeywords.Count];
                    for (int k = 0; k < profile.CustomKeywords.Count; k++)
                    {
                        customKeywords[k] = CustomKeywordDto.FromCustomKeyword(profile.CustomKeywords[k]);
                    }
                }

                dtos.Add(new CharacterProfileDto(
                    unitId: unitId,
                    displayName: profile.DisplayName,
                    title: profile.Title,
                    roleType: roleType,
                    rarity: profile.Rarity,
                    maxHp: maxHp,
                    attack: attack,
                    defense: defense,
                    speed: speed,
                    basicAttack: new BasicAttackDto(
                        profile.BasicAttackName,
                        profile.BasicAttackDescription,
                        profile.BasicAttackMultiplier,
                        profile.BasicAttackEffects,
                        profile.BasicAttackTargetPattern,
                        profile.BasicAttackMultiplierMode),
                    ultimate: new UltimateDto(
                        profile.UltimateName,
                        profile.UltimateDescription,
                        profile.UltimateMultiplier,
                        profile.UltimateEffects,
                        profile.UltimateTargetPattern,
                        profile.UltimateMultiplierMode),
                    passive: new PassiveLayersDto(
                        name: dtoPassiveName,
                        roleLayer: dtoRoleLayer,
                        persistentLayer: profile.PassivePersistentLayer,
                        triggerLayer: profile.PassiveTriggerLayer),
                    element: profile.Element,
                    critRate: null,
                    critResist: null,
                    blockRate: null,
                    pierceRate: null,
                    maxUltimatePoints: null,
                    customKeywords: customKeywords,
                    teamSide: TeamSide.Enemy,
                    isPlayerRoster: false,
                    schemaVersion: CharacterProfileDto.CurrentSchemaVersion));
            }

            return new CharacterDatabase(dtos);
        }
    }
}
