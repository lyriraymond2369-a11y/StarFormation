using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Map
{
    /// <summary>
    /// 地图配置 JSON 校验与加载异常（附带来源文件名与字段路径）。
    /// </summary>
    public sealed class MapDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public MapDataValidationException(string message, string fieldPath = "$", string sourceName = null)
            : base(FormatMessage(message, fieldPath, sourceName))
        {
            RawMessage = message ?? string.Empty;
            FieldPath = string.IsNullOrWhiteSpace(fieldPath) ? "$" : fieldPath;
            SourceName = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : sourceName;
        }

        private static string FormatMessage(string message, string fieldPath, string sourceName)
        {
            string sourcePrefix = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"[{sourceName}] ";
            string pathSuffix = string.IsNullOrWhiteSpace(fieldPath) ? string.Empty : $" (path: {fieldPath})";
            return $"{sourcePrefix}{message}{pathSuffix}";
        }
    }

    /// <summary>
    /// 只读大地图配置定义（不可变值对象，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class MapConfigDefinition
    {
        private readonly string _mapId;
        private readonly string _displayName;
        private readonly string _description;
        private readonly MapConfig _config;

        /// <summary>地图配置全局唯一 ID（如 MAP_DEFAULT_ACT1）。</summary>
        public string MapId => _mapId;

        /// <summary>地图中文显示名。</summary>
        public string DisplayName => _displayName;

        /// <summary>地图说明文案。</summary>
        public string Description => _description;

        /// <summary>对应的不可变 <see cref="MapConfig"/> 实例。</summary>
        public MapConfig Config => _config;

        public MapConfigDefinition(
            string mapId,
            string displayName,
            MapConfig config,
            string description = null)
        {
            if (mapId == null)
            {
                throw new ArgumentNullException(nameof(mapId));
            }

            if (string.IsNullOrWhiteSpace(mapId))
            {
                throw new ArgumentException("MapId cannot be empty or whitespace.", nameof(mapId));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            _mapId = mapId.Trim();
            _displayName = displayName.Trim();
            _description = string.IsNullOrWhiteSpace(description) ? string.Empty : description.Trim();
            _config = config;
        }

        /// <summary>返回使用指定随机种子的新配置副本。</summary>
        public MapConfig WithSeed(int newSeed)
        {
            return _config.WithSeed(newSeed);
        }
    }

    /// <summary>
    /// 只读大地图配置目录（按 <c>mapId</c> 唯一索引，零 UnityEngine 依赖）。
    /// 支持外部 JSON 注入与回退内置默认目录（含 <see cref="DefaultAct1MapId"/>）。
    /// </summary>
    public sealed class MapConfigCatalog
    {
        /// <summary>内置默认第一幕大地图配置 ID（20 层）。</summary>
        public const string DefaultAct1MapId = "MAP_DEFAULT_ACT1";

        /// <summary>内置默认第二幕大地图配置 ID（20 层：寂静观测台）。</summary>
        public const string DefaultAct2MapId = "MAP_DEFAULT_ACT2";

        /// <summary>内置默认第三幕大地图配置 ID（20 层：裂隙核心 / 冻结星环）。</summary>
        public const string DefaultAct3MapId = "MAP_DEFAULT_ACT3";

        /// <summary>默认第一幕大地图层数（T81 扩展至 20 层）。</summary>
        public const int DefaultAct1LayerCount = 20;

        private sealed class InjectedDefaultHolder
        {
            public MapConfigCatalog Catalog;
        }

        private static readonly object DefaultLock = new object();
        private static readonly MapConfigCatalog DefaultInstance = CreateDefault();
        private static readonly InjectedDefaultHolder Injection = new InjectedDefaultHolder();

        private readonly IReadOnlyList<MapConfigDefinition> _definitions;
        private readonly IReadOnlyDictionary<string, MapConfigDefinition> _byId;

        /// <summary>默认只读地图配置目录单例（优先返回已注入的外部 JSON 目录，否则回退内置默认目录）。</summary>
        public static MapConfigCatalog Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return Injection.Catalog ?? DefaultInstance;
                }
            }
        }

        /// <summary>是否存在外部注入的默认地图配置目录。</summary>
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

        /// <summary>注入外部地图配置目录（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(MapConfigCatalog catalog)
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

        /// <summary>清除外部注入默认目录，回退内置默认目录（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                Injection.Catalog = null;
            }
        }

        /// <summary>目录中全部地图配置定义（只读）。</summary>
        public IReadOnlyList<MapConfigDefinition> All => _definitions;

        /// <summary>已登记地图配置总数。</summary>
        public int Count => _definitions.Count;

        public MapConfigCatalog(IReadOnlyList<MapConfigDefinition> definitions)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            var list = new List<MapConfigDefinition>(definitions.Count);
            var byId = new Dictionary<string, MapConfigDefinition>(definitions.Count, StringComparer.Ordinal);

            for (int i = 0; i < definitions.Count; i++)
            {
                MapConfigDefinition definition = definitions[i];
                if (definition == null)
                {
                    throw new ArgumentException(
                        "MapConfigCatalog cannot contain null MapConfigDefinition.",
                        nameof(definitions));
                }

                if (byId.ContainsKey(definition.MapId))
                {
                    throw new ArgumentException(
                        $"Duplicate MapId '{definition.MapId}' in MapConfigCatalog.",
                        nameof(definitions));
                }

                list.Add(definition);
                byId.Add(definition.MapId, definition);
            }

            _definitions = Array.AsReadOnly(list.ToArray());
            _byId = new ReadOnlyDictionary<string, MapConfigDefinition>(byId);
        }

        /// <summary>按 <paramref name="mapId"/> 精确查询地图配置定义。</summary>
        public bool TryGetById(string mapId, out MapConfigDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(mapId))
            {
                definition = null;
                return false;
            }

            return _byId.TryGetValue(mapId.Trim(), out definition);
        }

        /// <summary>按 <paramref name="mapId"/> 获取地图配置定义，未找到时抛出 <see cref="KeyNotFoundException"/>。</summary>
        public MapConfigDefinition GetById(string mapId)
        {
            if (TryGetById(mapId, out MapConfigDefinition definition))
            {
                return definition;
            }

            throw new KeyNotFoundException($"Map config '{mapId}' was not found in MapConfigCatalog.");
        }

        /// <summary>创建内置默认地图配置目录（包含 20 层 MAP_DEFAULT_ACT1 / ACT2 / ACT3）。</summary>
        public static MapConfigCatalog CreateDefault()
        {
            var act1Config = new MapConfig(
                layerCount: DefaultAct1LayerCount,
                minNodesPerLayer: MapConfig.DefaultMinNodesPerLayer,
                maxNodesPerLayer: MapConfig.DefaultMaxNodesPerLayer,
                seed: MapConfig.DefaultSeed,
                battleWeight: 38,
                eliteWeight: 16,
                eventWeight: 20,
                restWeight: 14,
                shopWeight: 14,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: true,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 18,
                guaranteeEventAndRewardOnEveryPath: true);

            var act1Def = new MapConfigDefinition(
                mapId: DefaultAct1MapId,
                displayName: "第一幕：星环航道",
                config: act1Config,
                description: "标准 20 层 Roguelike 星阵大地图（L1-L5 启程段、L6-L11 中盘扩张段、L12-L16 高压推进段、L17-L19 决战前哨、L20 终战 Boss），首层固定战斗，第 19 层保底休整，每 4-5 层稳定穿插商店与休整以支撑同系 2★ 融合与 4/8/12 共鸣。");

            var act2Config = new MapConfig(
                layerCount: DefaultAct1LayerCount,
                minNodesPerLayer: MapConfig.DefaultMinNodesPerLayer,
                maxNodesPerLayer: MapConfig.DefaultMaxNodesPerLayer,
                seed: 20260402,
                battleWeight: 36,
                eliteWeight: 18,
                eventWeight: 20,
                restWeight: 14,
                shopWeight: 14,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: true,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 18,
                guaranteeEventAndRewardOnEveryPath: true);

            var act2Def = new MapConfigDefinition(
                mapId: DefaultAct2MapId,
                displayName: "第二幕：寂静观测台",
                config: act2Config,
                description: "第二幕 20 层 Roguelike 星阵大地图（L1-L9 赤道外环、L10-L19 裁定哨列、L20 寂静观测台终战 Boss），首层固定战斗，第 19 层保底休整，每条路径保底包含事件与奖励节点。");

            var act3Config = new MapConfig(
                layerCount: DefaultAct1LayerCount,
                minNodesPerLayer: MapConfig.DefaultMinNodesPerLayer,
                maxNodesPerLayer: MapConfig.DefaultMaxNodesPerLayer,
                seed: 20260403,
                battleWeight: 34,
                eliteWeight: 20,
                eventWeight: 20,
                restWeight: 14,
                shopWeight: 14,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: true,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 18,
                guaranteeEventAndRewardOnEveryPath: true);

            var act3Def = new MapConfigDefinition(
                mapId: DefaultAct3MapId,
                displayName: "第三幕：裂隙核心与冻结星环",
                config: act3Config,
                description: "第三幕 20 层 Roguelike 星阵大地图（L1-L9 孢子暗流、L10-L19 折光冰阵、L20 裂隙核心/冻结星环终局 Boss），首层固定战斗，第 19 层保底休整，每条路径保底包含事件与奖励节点。");

            return new MapConfigCatalog(new[] { act1Def, act2Def, act3Def });
        }
    }

    /// <summary>
    /// 纯 C#、零外部依赖的大地图配置 JSON 解析与加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件解析、批量命名文本加载与目录加载。
    /// </summary>
    public static class MapConfigDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 1;
        public const int MinSupportedLayerCount = MapConfig.MinSupportedLayerCount;
        public const int MaxSupportedLayerCount = 30;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownMapKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "mapId",
            "displayName",
            "description",
            "layerCount",
            "minNodesPerLayer",
            "maxNodesPerLayer",
            "seed",
            "battleWeight",
            "eliteWeight",
            "eventWeight",
            "restWeight",
            "shopWeight",
            "rewardWeight",
            "forceFirstLayerBattle",
            "guaranteeRestBeforeBoss",
            "forbidConsecutiveElite",
            "forbidConsecutiveShop",
            "guaranteeEventAndRewardOnEveryPath"
        };

        /// <summary>从单份地图配置 JSON 文本严格解析并校验 <see cref="MapConfigDefinition"/>。</summary>
        public static MapConfigDefinition ParseMapConfig(string json, string sourceName = null)
        {
            return ParseMapConfigWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份地图配置 JSON 文本解析并校验 <see cref="MapConfigDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static MapConfigDefinition ParseMapConfigWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new MapDataValidationException("Map config JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                MapConfigDefinition definition = ParseMapObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new MapDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份地图配置 JSON 解析器。</summary>
        public static bool TryParseMapConfig(
            string json,
            out MapConfigDefinition definition,
            out string error,
            string sourceName = null)
        {
            try
            {
                definition = ParseMapConfig(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (MapDataValidationException ex)
            {
                definition = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                definition = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并校验 <see cref="MapConfigCatalog"/>。</summary>
        public static MapConfigCatalog LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并校验 <see cref="MapConfigCatalog"/>，同时返回全部非阻断诊断告警。
        /// </summary>
        public static MapConfigCatalog LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<MapConfigDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                MapConfigDefinition definition = ParseMapConfigWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(definition.MapId))
                {
                    throw new MapDataValidationException(
                        $"Duplicate mapId '{definition.MapId}' detected in map config catalog.",
                        "mapId",
                        entry.Key);
                }

                list.Add(definition);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new MapConfigCatalog(list);
        }

        /// <summary>从本地目录读取全部地图配置 JSON 文件并构建 <see cref="MapConfigCatalog"/>（按路径 Ordinal 排序）。</summary>
        public static MapConfigCatalog LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部地图配置 JSON 文件并构建 <see cref="MapConfigCatalog"/>，同时输出诊断告警。</summary>
        public static MapConfigCatalog LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new MapDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new MapDataValidationException($"Map config directory not found: '{directoryPath}'.", "directoryPath");
            }

            string pattern = string.IsNullOrWhiteSpace(searchPattern) ? "*.json" : searchPattern.Trim();
            SearchOption option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] files = Directory.GetFiles(directoryPath, pattern, option);
            Array.Sort(files, StringComparer.Ordinal);

            var namedTexts = new List<KeyValuePair<string, string>>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string fileName = Path.GetFileName(filePath);
                string json = File.ReadAllText(filePath, Utf8NoBom);
                namedTexts.Add(new KeyValuePair<string, string>(fileName, json));
            }

            return LoadFromNamedJsonTextsWithDiagnostics(namedTexts, out warnings);
        }

        private static MapConfigDefinition ParseMapObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string schemaPath = SimpleJsonReader.JoinPath(prefix, "schemaVersion");
            int schemaVersion = SimpleJsonReader.OptionalInt(root, "schemaVersion", CurrentSchemaVersion, schemaPath, sourceName);
            if (schemaVersion < 1)
            {
                throw new MapDataValidationException(
                    $"Property 'schemaVersion' must be >= 1, got {schemaVersion}.",
                    schemaPath,
                    sourceName);
            }

            if (schemaVersion > CurrentSchemaVersion)
            {
                AddWarning(
                    warnings,
                    sourceName,
                    schemaPath,
                    $"Map config schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string mapIdPath = SimpleJsonReader.JoinPath(prefix, "mapId");
            string mapId = SimpleJsonReader.RequireString(root, "mapId", mapIdPath, sourceName).Trim();
            RejectForbiddenChar(mapId, mapIdPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.RequireString(root, "displayName", displayNamePath, sourceName).Trim();
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            string descPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.OptionalString(root, "description", string.Empty, descPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(description, descPath, sourceName);

            string layerCountPath = SimpleJsonReader.JoinPath(prefix, "layerCount");
            int layerCount = SimpleJsonReader.RequireInt(root, "layerCount", layerCountPath, sourceName);
            if (layerCount < MinSupportedLayerCount || layerCount > MaxSupportedLayerCount)
            {
                throw new MapDataValidationException(
                    $"Property 'layerCount' must be in [{MinSupportedLayerCount}..{MaxSupportedLayerCount}], got {layerCount}.",
                    layerCountPath,
                    sourceName);
            }

            string minNodesPath = SimpleJsonReader.JoinPath(prefix, "minNodesPerLayer");
            int minNodesPerLayer = SimpleJsonReader.OptionalInt(
                root,
                "minNodesPerLayer",
                MapConfig.DefaultMinNodesPerLayer,
                minNodesPath,
                sourceName);
            if (minNodesPerLayer < 1)
            {
                throw new MapDataValidationException(
                    $"Property 'minNodesPerLayer' must be >= 1, got {minNodesPerLayer}.",
                    minNodesPath,
                    sourceName);
            }

            string maxNodesPath = SimpleJsonReader.JoinPath(prefix, "maxNodesPerLayer");
            int maxNodesPerLayer = SimpleJsonReader.OptionalInt(
                root,
                "maxNodesPerLayer",
                Math.Max(minNodesPerLayer, MapConfig.DefaultMaxNodesPerLayer),
                maxNodesPath,
                sourceName);
            if (maxNodesPerLayer < minNodesPerLayer)
            {
                throw new MapDataValidationException(
                    $"Property 'maxNodesPerLayer' ({maxNodesPerLayer}) must be >= 'minNodesPerLayer' ({minNodesPerLayer}).",
                    maxNodesPath,
                    sourceName);
            }

            int seed = SimpleJsonReader.OptionalInt(
                root,
                "seed",
                MapConfig.DefaultSeed,
                SimpleJsonReader.JoinPath(prefix, "seed"),
                sourceName);

            int battleWeight = ParseNonNegativeWeight(root, "battleWeight", MapConfig.DefaultBattleWeight, prefix, sourceName);
            int eliteWeight = ParseNonNegativeWeight(root, "eliteWeight", MapConfig.DefaultEliteWeight, prefix, sourceName);
            int eventWeight = ParseNonNegativeWeight(root, "eventWeight", MapConfig.DefaultEventWeight, prefix, sourceName);
            int restWeight = ParseNonNegativeWeight(root, "restWeight", MapConfig.DefaultRestWeight, prefix, sourceName);
            int shopWeight = ParseNonNegativeWeight(root, "shopWeight", MapConfig.DefaultShopWeight, prefix, sourceName);
            int rewardWeight = ParseNonNegativeWeight(root, "rewardWeight", MapConfig.DefaultRewardWeight, prefix, sourceName);

            long totalWeight = (long)battleWeight
                + eliteWeight
                + eventWeight
                + restWeight
                + shopWeight
                + rewardWeight;
            if (totalWeight <= 0)
            {
                throw new MapDataValidationException(
                    "At least one node type weight must be positive (all weights are 0).",
                    prefix,
                    sourceName);
            }

            bool forceFirstLayerBattle = SimpleJsonReader.OptionalBool(
                root,
                "forceFirstLayerBattle",
                true,
                SimpleJsonReader.JoinPath(prefix, "forceFirstLayerBattle"),
                sourceName);
            bool guaranteeRestBeforeBoss = SimpleJsonReader.OptionalBool(
                root,
                "guaranteeRestBeforeBoss",
                true,
                SimpleJsonReader.JoinPath(prefix, "guaranteeRestBeforeBoss"),
                sourceName);
            bool forbidConsecutiveElite = SimpleJsonReader.OptionalBool(
                root,
                "forbidConsecutiveElite",
                true,
                SimpleJsonReader.JoinPath(prefix, "forbidConsecutiveElite"),
                sourceName);
            bool forbidConsecutiveShop = SimpleJsonReader.OptionalBool(
                root,
                "forbidConsecutiveShop",
                true,
                SimpleJsonReader.JoinPath(prefix, "forbidConsecutiveShop"),
                sourceName);
            bool guaranteeEventAndRewardOnEveryPath = SimpleJsonReader.OptionalBool(
                root,
                "guaranteeEventAndRewardOnEveryPath",
                true,
                SimpleJsonReader.JoinPath(prefix, "guaranteeEventAndRewardOnEveryPath"),
                sourceName);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownMapKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on map config '{mapId}'; ignored for forward compatibility.");
                }
            }

            try
            {
                var config = new MapConfig(
                    layerCount: layerCount,
                    minNodesPerLayer: minNodesPerLayer,
                    maxNodesPerLayer: maxNodesPerLayer,
                    seed: seed,
                    battleWeight: battleWeight,
                    eliteWeight: eliteWeight,
                    eventWeight: eventWeight,
                    restWeight: restWeight,
                    shopWeight: shopWeight,
                    forceFirstLayerBattle: forceFirstLayerBattle,
                    guaranteeRestBeforeBoss: guaranteeRestBeforeBoss,
                    forbidConsecutiveElite: forbidConsecutiveElite,
                    forbidConsecutiveShop: forbidConsecutiveShop,
                    rewardWeight: rewardWeight,
                    guaranteeEventAndRewardOnEveryPath: guaranteeEventAndRewardOnEveryPath);

                return new MapConfigDefinition(mapId, displayName, config, description);
            }
            catch (ArgumentException ex)
            {
                throw new MapDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static int ParseNonNegativeWeight(
            Dictionary<string, object> root,
            string key,
            int defaultValue,
            string prefix,
            string sourceName)
        {
            string path = SimpleJsonReader.JoinPath(prefix, key);
            int value = SimpleJsonReader.OptionalInt(root, key, defaultValue, path, sourceName);
            if (value < 0)
            {
                throw new MapDataValidationException(
                    $"Property '{key}' must be >= 0, got {value}.",
                    path,
                    sourceName);
            }

            return value;
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new MapDataValidationException(
                    "Text contains forbidden character U+25B6 (replace with ASCII '>' or remove).",
                    path,
                    sourceName);
            }
        }

        private static void AddWarning(List<string> warnings, string sourceName, string path, string message)
        {
            if (warnings == null)
            {
                return;
            }

            string sourcePrefix = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"[{sourceName}] ";
            string pathSuffix = string.IsNullOrWhiteSpace(path) ? string.Empty : $" (path: {path})";
            warnings.Add($"{sourcePrefix}{message}{pathSuffix}");
        }
    }
}
