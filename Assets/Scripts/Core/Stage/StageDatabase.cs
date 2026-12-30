using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 模块化关卡/波段 JSON 校验与加载异常（附带来源文件名与字段路径，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class StageDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public StageDataValidationException(string message, string fieldPath = "$", string sourceName = null)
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
    /// 模块化章节/波段只读定义（不可变值对象，零 UnityEngine 依赖）：
    /// 描述某段层数区间（<see cref="LayerMin"/>..<see cref="LayerMax"/>）内引用的房间池、难度缩放与音乐/主题标签。
    /// </summary>
    public sealed class StageDefinition
    {
        private readonly int _schemaVersion;
        private readonly string _stageId;
        private readonly string _actId;
        private readonly string _displayName;
        private readonly string _description;
        private readonly int _layerMin;
        private readonly int _layerMax;
        private readonly IReadOnlyList<string> _roomPoolIds;
        private readonly double _difficultyScale;
        private readonly string _musicTag;
        private readonly string _themeTag;

        /// <summary>JSON Schema 版本号（默认 1）。</summary>
        public int SchemaVersion => _schemaVersion;

        /// <summary>波段/关卡全局唯一 ID（如 STAGE_ACT1_01_启程航段）。</summary>
        public string StageId => _stageId;

        /// <summary>所属章节/大地图 ID（如 MAP_DEFAULT_ACT1；留空表示通用波段）。</summary>
        public string ActId => _actId;

        /// <summary>波段显示名。</summary>
        public string DisplayName => _displayName;

        /// <summary>波段说明文案。</summary>
        public string Description => _description;

        /// <summary>波段覆盖的最小层数（1 起始，含边界）。</summary>
        public int LayerMin => _layerMin;

        /// <summary>波段覆盖的最大层数（含边界，>= LayerMin）。</summary>
        public int LayerMax => _layerMax;

        /// <summary>该波段引用的模块化房间 ID 池（去重只读）。</summary>
        public IReadOnlyList<string> RoomPoolIds => _roomPoolIds;

        /// <summary>波段难度缩放系数（默认 1.0，必须 > 0）。</summary>
        public double DifficultyScale => _difficultyScale;

        /// <summary>波段默认背景音乐标签（如 bgm_battle_s1）。</summary>
        public string MusicTag => _musicTag;

        /// <summary>波段视觉/叙事主题标签（如 theme_act1_outpost）。</summary>
        public string ThemeTag => _themeTag;

        public StageDefinition(
            string stageId,
            int layerMin,
            int layerMax,
            IReadOnlyList<string> roomPoolIds,
            double difficultyScale = 1.0,
            string musicTag = null,
            string themeTag = null,
            string displayName = null,
            string description = null,
            string actId = null,
            int schemaVersion = 1)
        {
            if (schemaVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(schemaVersion), schemaVersion, "SchemaVersion must be >= 1.");
            }

            if (string.IsNullOrWhiteSpace(stageId))
            {
                throw new ArgumentException("StageId cannot be null or whitespace.", nameof(stageId));
            }

            if (layerMin < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(layerMin), layerMin, "LayerMin must be >= 1.");
            }

            if (layerMax < layerMin)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layerMax),
                    layerMax,
                    $"LayerMax ({layerMax}) must be >= LayerMin ({layerMin}).");
            }

            if (roomPoolIds == null || roomPoolIds.Count == 0)
            {
                throw new ArgumentException("RoomPoolIds must contain at least one roomId.", nameof(roomPoolIds));
            }

            if (double.IsNaN(difficultyScale) || double.IsInfinity(difficultyScale) || difficultyScale <= 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(difficultyScale),
                    difficultyScale,
                    "DifficultyScale must be a finite number > 0.");
            }

            var copiedPool = new List<string>(roomPoolIds.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < roomPoolIds.Count; i++)
            {
                string rawId = roomPoolIds[i];
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    throw new ArgumentException($"RoomPoolIds[{i}] cannot be null or whitespace.", nameof(roomPoolIds));
                }

                string trimmedId = rawId.Trim();
                if (!seen.Add(trimmedId))
                {
                    throw new ArgumentException($"Duplicate roomId '{trimmedId}' in RoomPoolIds.", nameof(roomPoolIds));
                }

                copiedPool.Add(trimmedId);
            }

            _schemaVersion = schemaVersion;
            _stageId = stageId.Trim();
            _actId = string.IsNullOrWhiteSpace(actId) ? string.Empty : actId.Trim();
            _displayName = string.IsNullOrWhiteSpace(displayName) ? _stageId : displayName.Trim();
            _description = string.IsNullOrWhiteSpace(description) ? string.Empty : description.Trim();
            _layerMin = layerMin;
            _layerMax = layerMax;
            _roomPoolIds = Array.AsReadOnly(copiedPool.ToArray());
            _difficultyScale = difficultyScale;
            _musicTag = string.IsNullOrWhiteSpace(musicTag) ? string.Empty : musicTag.Trim();
            _themeTag = string.IsNullOrWhiteSpace(themeTag) ? string.Empty : themeTag.Trim();
        }

        /// <summary>判断指定层数（1 起始）是否落在本波段区间内。</summary>
        public bool CoversLayer(int layer)
        {
            return layer >= _layerMin && layer <= _layerMax;
        }
    }

    /// <summary>
    /// 模块化关卡按层覆盖度与悬空引用校验报告（不可变快照，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class StageCoverageValidationResult
    {
        private readonly int _totalLayers;
        private readonly string _actId;
        private readonly IReadOnlyList<string> _errors;
        private readonly IReadOnlyList<string> _warnings;
        private readonly IReadOnlyList<string> _danglingRoomIds;
        private readonly IReadOnlyList<int> _uncoveredLayers;

        public int TotalLayers => _totalLayers;
        public string ActId => _actId;
        public bool IsValid => _errors.Count == 0;
        public bool HasWarnings => _warnings.Count > 0;
        public IReadOnlyList<string> Errors => _errors;
        public IReadOnlyList<string> Warnings => _warnings;
        public IReadOnlyList<string> DanglingRoomIds => _danglingRoomIds;
        public IReadOnlyList<int> UncoveredLayers => _uncoveredLayers;

        public StageCoverageValidationResult(
            int totalLayers,
            string actId,
            IReadOnlyList<string> errors,
            IReadOnlyList<string> warnings,
            IReadOnlyList<string> danglingRoomIds,
            IReadOnlyList<int> uncoveredLayers)
        {
            _totalLayers = totalLayers;
            _actId = string.IsNullOrWhiteSpace(actId) ? string.Empty : actId.Trim();
            _errors = errors ?? Array.Empty<string>();
            _warnings = warnings ?? Array.Empty<string>();
            _danglingRoomIds = danglingRoomIds ?? Array.Empty<string>();
            _uncoveredLayers = uncoveredLayers ?? Array.Empty<int>();
        }

        /// <summary>输出零禁用字符（无 U+25B6）的可读校验摘要。</summary>
        public string FormatSummary()
        {
            var sb = new StringBuilder();
            string actLabel = string.IsNullOrEmpty(_actId) ? "ALL" : _actId;
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "[StageCoverageValidation] Act={0}, TotalLayers={1}, Valid={2}, Errors={3}, Warnings={4}, DanglingRooms={5}, UncoveredLayers={6}",
                actLabel,
                _totalLayers,
                IsValid,
                _errors.Count,
                _warnings.Count,
                _danglingRoomIds.Count,
                _uncoveredLayers.Count);

            for (int i = 0; i < _errors.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [ERROR] ").Append(_errors[i]);
            }

            for (int i = 0; i < _warnings.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [WARN] ").Append(_warnings[i]);
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// 只读模块化关卡/波段数据库契约（零 UnityEngine 依赖）。
    /// </summary>
    public interface IStageDatabase
    {
        int Count { get; }
        IReadOnlyList<StageDefinition> AllStages { get; }
        bool Contains(string stageId);
        bool TryGetStage(string stageId, out StageDefinition stage);
        StageDefinition GetStage(string stageId);
        IReadOnlyList<StageDefinition> GetStagesByAct(string actId);
        bool TryGetStageForLayer(int layer, out StageDefinition stage, string actId = null);
        IReadOnlyList<StageDefinition> GetStagesForLayer(int layer, string actId = null);
        StageCoverageValidationResult ValidateCoverage(
            IRoomDatabase roomDatabase,
            int totalLayers,
            string actId = null,
            IReadOnlyList<MapNodeType> requiredMiddleLayerNodeTypes = null);
    }

    /// <summary>
    /// 不可变、线程安全的模块化关卡/波段内存数据库（零 UnityEngine 依赖）：
    /// 支持外部 JSON 注入、按章节与层数检索，以及对 <see cref="IRoomDatabase"/> 执行按层覆盖度与零悬空引用校验。
    /// </summary>
    public sealed class StageDatabase : IStageDatabase
    {
        private static readonly MapNodeType[] DefaultMiddleLayerNodeTypes =
        {
            MapNodeType.Battle,
            MapNodeType.Elite,
            MapNodeType.Event,
            MapNodeType.Reward,
            MapNodeType.Shop,
            MapNodeType.Rest
        };

        private static readonly object DefaultLock = new object();
        private static StageDatabase _injectedDefault;

        /// <summary>空关卡数据库快照。</summary>
        public static readonly StageDatabase Empty = new StageDatabase(Array.Empty<StageDefinition>());

        private readonly IReadOnlyList<StageDefinition> _allStages;
        private readonly IReadOnlyDictionary<string, StageDefinition> _byStageId;

        /// <summary>当前生效的默认关卡数据库（优先返回已注入数据库，否则返回空库）。</summary>
        public static StageDatabase Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault ?? Empty;
                }
            }
        }

        /// <summary>是否存在外部注入的默认关卡数据库。</summary>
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

        /// <summary>注入外部关卡数据库（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(StageDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            lock (DefaultLock)
            {
                _injectedDefault = database;
            }
        }

        /// <summary>清除外部注入默认库（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                _injectedDefault = null;
            }
        }

        public int Count => _allStages.Count;
        public IReadOnlyList<StageDefinition> AllStages => _allStages;

        public StageDatabase(IEnumerable<StageDefinition> stages)
        {
            if (stages == null)
            {
                throw new ArgumentNullException(nameof(stages));
            }

            var list = new List<StageDefinition>();
            var byId = new Dictionary<string, StageDefinition>(StringComparer.Ordinal);

            foreach (StageDefinition stage in stages)
            {
                if (stage == null)
                {
                    throw new StageDataValidationException("StageDatabase cannot contain null StageDefinition.", "$");
                }

                if (byId.ContainsKey(stage.StageId))
                {
                    throw new StageDataValidationException(
                        $"Duplicate stageId '{stage.StageId}' in StageDatabase.",
                        "stageId");
                }

                list.Add(stage);
                byId.Add(stage.StageId, stage);
            }

            list.Sort((a, b) =>
            {
                int actCmp = StringComparer.Ordinal.Compare(a.ActId, b.ActId);
                if (actCmp != 0)
                {
                    return actCmp;
                }

                int minCmp = a.LayerMin.CompareTo(b.LayerMin);
                if (minCmp != 0)
                {
                    return minCmp;
                }

                int maxCmp = a.LayerMax.CompareTo(b.LayerMax);
                return maxCmp != 0 ? maxCmp : StringComparer.Ordinal.Compare(a.StageId, b.StageId);
            });

            _allStages = list.Count == 0 ? Array.Empty<StageDefinition>() : Array.AsReadOnly(list.ToArray());
            _byStageId = new ReadOnlyDictionary<string, StageDefinition>(byId);
        }

        public bool Contains(string stageId)
        {
            if (string.IsNullOrWhiteSpace(stageId))
            {
                return false;
            }

            return _byStageId.ContainsKey(stageId.Trim());
        }

        public bool TryGetStage(string stageId, out StageDefinition stage)
        {
            if (string.IsNullOrWhiteSpace(stageId))
            {
                stage = null;
                return false;
            }

            return _byStageId.TryGetValue(stageId.Trim(), out stage);
        }

        public StageDefinition GetStage(string stageId)
        {
            if (!TryGetStage(stageId, out StageDefinition stage))
            {
                throw new KeyNotFoundException($"Stage '{stageId}' was not found in StageDatabase.");
            }

            return stage;
        }

        public IReadOnlyList<StageDefinition> GetStagesByAct(string actId)
        {
            if (string.IsNullOrWhiteSpace(actId))
            {
                return _allStages;
            }

            string normalized = actId.Trim();
            var matched = new List<StageDefinition>();
            for (int i = 0; i < _allStages.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_allStages[i].ActId, normalized))
                {
                    matched.Add(_allStages[i]);
                }
            }

            return matched.Count == 0 ? Array.Empty<StageDefinition>() : Array.AsReadOnly(matched.ToArray());
        }

        public bool TryGetStageForLayer(int layer, out StageDefinition stage, string actId = null)
        {
            if (layer < 1)
            {
                stage = null;
                return false;
            }

            IReadOnlyList<StageDefinition> scope = GetStagesByAct(actId);
            for (int i = 0; i < scope.Count; i++)
            {
                if (scope[i].CoversLayer(layer))
                {
                    stage = scope[i];
                    return true;
                }
            }

            stage = null;
            return false;
        }

        public IReadOnlyList<StageDefinition> GetStagesForLayer(int layer, string actId = null)
        {
            if (layer < 1)
            {
                return Array.Empty<StageDefinition>();
            }

            IReadOnlyList<StageDefinition> scope = GetStagesByAct(actId);
            var matched = new List<StageDefinition>();
            for (int i = 0; i < scope.Count; i++)
            {
                if (scope[i].CoversLayer(layer))
                {
                    matched.Add(scope[i]);
                }
            }

            return matched.Count == 0 ? Array.Empty<StageDefinition>() : Array.AsReadOnly(matched.ToArray());
        }

        public StageCoverageValidationResult ValidateCoverage(
            IRoomDatabase roomDatabase,
            int totalLayers,
            string actId = null,
            IReadOnlyList<MapNodeType> requiredMiddleLayerNodeTypes = null)
        {
            if (roomDatabase == null)
            {
                throw new ArgumentNullException(nameof(roomDatabase));
            }

            if (totalLayers < MapConfig.MinSupportedLayerCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(totalLayers),
                    totalLayers,
                    $"TotalLayers must be >= {MapConfig.MinSupportedLayerCount}.");
            }

            IReadOnlyList<StageDefinition> scope = GetStagesByAct(actId);
            IReadOnlyList<MapNodeType> middleTypes = requiredMiddleLayerNodeTypes ?? DefaultMiddleLayerNodeTypes;

            var errors = new List<string>();
            var warnings = new List<string>();
            var danglingSet = new HashSet<string>(StringComparer.Ordinal);
            var danglingList = new List<string>();
            var uncoveredLayers = new List<int>();

            if (scope.Count == 0)
            {
                errors.Add(string.IsNullOrWhiteSpace(actId)
                    ? "StageDatabase contains no stages."
                    : $"StageDatabase contains no stages for actId '{actId.Trim()}'.");
            }

            // 1. 校验每个波段的 roomPoolIds 零悬空引用，且每个房间与波段层数区间至少有交集
            for (int i = 0; i < scope.Count; i++)
            {
                StageDefinition stage = scope[i];
                if (stage.LayerMin > totalLayers)
                {
                    warnings.Add($"Stage '{stage.StageId}' layer range [{stage.LayerMin}..{stage.LayerMax}] exceeds totalLayers {totalLayers}.");
                }

                for (int r = 0; r < stage.RoomPoolIds.Count; r++)
                {
                    string roomId = stage.RoomPoolIds[r];
                    if (!roomDatabase.TryGetRoom(roomId, out RoomDefinition room))
                    {
                        errors.Add($"Stage '{stage.StageId}' references dangling roomId '{roomId}' not found in RoomDatabase.");
                        if (danglingSet.Add(roomId))
                        {
                            danglingList.Add(roomId);
                        }

                        continue;
                    }

                    bool overlaps = room.LayerMax >= stage.LayerMin && room.LayerMin <= stage.LayerMax;
                    if (!overlaps)
                    {
                        errors.Add(
                            $"Stage '{stage.StageId}' [{stage.LayerMin}..{stage.LayerMax}] references room '{room.RoomId}' whose layer range [{room.LayerMin}..{room.LayerMax}] does not overlap.");
                    }

                    if (room.Weight <= 0)
                    {
                        warnings.Add($"Stage '{stage.StageId}' references room '{room.RoomId}' with non-positive weight ({room.Weight}).");
                    }
                }
            }

            // 2. 逐层校验 1..totalLayers 的波段覆盖与各节点类型房间池零断层
            for (int layer = 1; layer <= totalLayers; layer++)
            {
                IReadOnlyList<StageDefinition> layerStages = GetStagesForLayer(layer, actId);
                if (layerStages.Count == 0)
                {
                    uncoveredLayers.Add(layer);
                    errors.Add($"Layer {layer} is not covered by any StageDefinition.");
                    continue;
                }

                if (layerStages.Count > 1)
                {
                    warnings.Add($"Layer {layer} is covered by {layerStages.Count} overlapping stages.");
                }

                var eligibleTypesAtLayer = new HashSet<MapNodeType>();
                for (int s = 0; s < layerStages.Count; s++)
                {
                    StageDefinition stage = layerStages[s];
                    for (int r = 0; r < stage.RoomPoolIds.Count; r++)
                    {
                        if (!roomDatabase.TryGetRoom(stage.RoomPoolIds[r], out RoomDefinition room))
                        {
                            continue;
                        }

                        if (room.Weight > 0 && layer >= room.LayerMin && layer <= room.LayerMax)
                        {
                            eligibleTypesAtLayer.Add(room.NodeType);
                        }
                    }
                }

                if (layer == 1)
                {
                    if (!eligibleTypesAtLayer.Contains(MapNodeType.Battle))
                    {
                        errors.Add("Layer 1 (start layer) has no eligible Battle room in its stage roomPoolIds.");
                    }
                }
                else if (layer == totalLayers)
                {
                    if (!eligibleTypesAtLayer.Contains(MapNodeType.Boss))
                    {
                        errors.Add($"Layer {totalLayers} (Boss layer) has no eligible Boss room in its stage roomPoolIds.");
                    }
                }
                else
                {
                    for (int t = 0; t < middleTypes.Count; t++)
                    {
                        MapNodeType requiredType = middleTypes[t];
                        if (!eligibleTypesAtLayer.Contains(requiredType))
                        {
                            errors.Add(
                                $"Layer {layer} has no eligible '{requiredType}' room in its stage roomPoolIds.");
                        }
                    }
                }
            }

            return new StageCoverageValidationResult(
                totalLayers: totalLayers,
                actId: actId,
                errors: errors.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(errors.ToArray()),
                warnings: warnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warnings.ToArray()),
                danglingRoomIds: danglingList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(danglingList.ToArray()),
                uncoveredLayers: uncoveredLayers.Count == 0 ? Array.Empty<int>() : Array.AsReadOnly(uncoveredLayers.ToArray()));
        }
    }
}
