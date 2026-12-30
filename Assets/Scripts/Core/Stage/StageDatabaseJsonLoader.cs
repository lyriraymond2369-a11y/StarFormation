using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 纯 C#、零外部依赖的模块化关卡/波段 JSON 加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件解析、批量命名文本加载、目录加载，以及按层数校验房间池覆盖度与零悬空引用。
    /// </summary>
    public static class StageDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 1;
        public const double DefaultDifficultyScale = 1.0;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownStageKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "stageId",
            "actId",
            "displayName",
            "description",
            "layerMin",
            "layerMax",
            "roomPoolIds",
            "difficultyScale",
            "musicTag",
            "themeTag"
        };

        /// <summary>从单份关卡/波段 JSON 文本严格解析并校验 <see cref="StageDefinition"/>。</summary>
        public static StageDefinition ParseStageDefinition(string json, string sourceName = null)
        {
            return ParseStageDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份关卡/波段 JSON 文本解析并校验 <see cref="StageDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static StageDefinition ParseStageDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new StageDataValidationException("Stage JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                StageDefinition definition = ParseStageObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new StageDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份关卡/波段 JSON 解析器。</summary>
        public static bool TryParseStageDefinition(
            string json,
            out StageDefinition definition,
            out string error,
            string sourceName = null)
        {
            try
            {
                definition = ParseStageDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (StageDataValidationException ex)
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

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="StageDatabase"/>。</summary>
        public static StageDatabase LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="StageDatabase"/>，同时返回全部非阻断诊断告警。
        /// </summary>
        public static StageDatabase LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<StageDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                StageDefinition definition = ParseStageDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(definition.StageId))
                {
                    throw new StageDataValidationException(
                        $"Duplicate stageId '{definition.StageId}' detected in stage database.",
                        "stageId",
                        entry.Key);
                }

                list.Add(definition);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new StageDatabase(list);
        }

        /// <summary>从本地目录读取全部关卡/波段 JSON 文件并构建 <see cref="StageDatabase"/>（按路径 Ordinal 排序）。</summary>
        public static StageDatabase LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部关卡/波段 JSON 文件并构建 <see cref="StageDatabase"/>，同时输出诊断告警。</summary>
        public static StageDatabase LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new StageDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new StageDataValidationException($"Stages directory not found: '{directoryPath}'.", "directoryPath");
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

        /// <summary>
        /// 按指定总层数对 <paramref name="stageDatabase"/> 与 <paramref name="roomDatabase"/> 执行房间池覆盖度与零悬空引用校验。
        /// </summary>
        public static StageCoverageValidationResult ValidateAgainstRoomDatabase(
            IStageDatabase stageDatabase,
            IRoomDatabase roomDatabase,
            int totalLayers,
            string actId = null,
            IReadOnlyList<MapNodeType> requiredMiddleLayerNodeTypes = null)
        {
            if (stageDatabase == null)
            {
                throw new ArgumentNullException(nameof(stageDatabase));
            }

            return stageDatabase.ValidateCoverage(roomDatabase, totalLayers, actId, requiredMiddleLayerNodeTypes);
        }

        private static StageDefinition ParseStageObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string schemaPath = SimpleJsonReader.JoinPath(prefix, "schemaVersion");
            int schemaVersion = SimpleJsonReader.OptionalInt(root, "schemaVersion", CurrentSchemaVersion, schemaPath, sourceName);
            if (schemaVersion < 1)
            {
                throw new StageDataValidationException(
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
                    $"Stage schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string stageIdPath = SimpleJsonReader.JoinPath(prefix, "stageId");
            string stageId = SimpleJsonReader.RequireString(root, "stageId", stageIdPath, sourceName).Trim();
            RejectForbiddenChar(stageId, stageIdPath, sourceName);

            string actIdPath = SimpleJsonReader.JoinPath(prefix, "actId");
            string actId = SimpleJsonReader.OptionalString(root, "actId", string.Empty, actIdPath, sourceName) ?? string.Empty;
            RejectForbiddenChar(actId, actIdPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.OptionalString(root, "displayName", stageId, displayNamePath, sourceName) ?? stageId;
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            string descPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.OptionalString(root, "description", string.Empty, descPath, sourceName) ?? string.Empty;
            RejectForbiddenChar(description, descPath, sourceName);

            string layerMinPath = SimpleJsonReader.JoinPath(prefix, "layerMin");
            int layerMin = SimpleJsonReader.RequireInt(root, "layerMin", layerMinPath, sourceName);
            if (layerMin < 1)
            {
                throw new StageDataValidationException(
                    $"Property 'layerMin' must be >= 1, got {layerMin}.",
                    layerMinPath,
                    sourceName);
            }

            string layerMaxPath = SimpleJsonReader.JoinPath(prefix, "layerMax");
            int layerMax = SimpleJsonReader.RequireInt(root, "layerMax", layerMaxPath, sourceName);
            if (layerMax < layerMin)
            {
                throw new StageDataValidationException(
                    $"Property 'layerMax' ({layerMax}) must be >= 'layerMin' ({layerMin}).",
                    layerMaxPath,
                    sourceName);
            }

            string roomPoolPath = SimpleJsonReader.JoinPath(prefix, "roomPoolIds");
            List<object> rawPool = SimpleJsonReader.RequireArray(root, "roomPoolIds", roomPoolPath, sourceName);
            if (rawPool.Count == 0)
            {
                throw new StageDataValidationException(
                    "Property 'roomPoolIds' must contain at least one roomId.",
                    roomPoolPath,
                    sourceName);
            }

            var roomPoolIds = new List<string>(rawPool.Count);
            var seenRoomIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawPool.Count; i++)
            {
                string elemPath = $"{roomPoolPath}[{i}]";
                if (!(rawPool[i] is string rawRoomId) || string.IsNullOrWhiteSpace(rawRoomId))
                {
                    throw new StageDataValidationException(
                        $"Element at '{elemPath}' must be a non-empty string.",
                        elemPath,
                        sourceName);
                }

                string trimmedRoomId = rawRoomId.Trim();
                RejectForbiddenChar(trimmedRoomId, elemPath, sourceName);
                if (!seenRoomIds.Add(trimmedRoomId))
                {
                    throw new StageDataValidationException(
                        $"Duplicate roomId '{trimmedRoomId}' in 'roomPoolIds'.",
                        elemPath,
                        sourceName);
                }

                roomPoolIds.Add(trimmedRoomId);
            }

            string diffPath = SimpleJsonReader.JoinPath(prefix, "difficultyScale");
            double difficultyScale = SimpleJsonReader.OptionalDouble(
                root,
                "difficultyScale",
                DefaultDifficultyScale,
                diffPath,
                sourceName);
            if (double.IsNaN(difficultyScale) || double.IsInfinity(difficultyScale) || difficultyScale <= 0.0)
            {
                throw new StageDataValidationException(
                    $"Property 'difficultyScale' must be a finite number > 0, got {difficultyScale}.",
                    diffPath,
                    sourceName);
            }

            string musicTagPath = SimpleJsonReader.JoinPath(prefix, "musicTag");
            string musicTag = SimpleJsonReader.OptionalString(root, "musicTag", string.Empty, musicTagPath, sourceName) ?? string.Empty;
            RejectForbiddenChar(musicTag, musicTagPath, sourceName);

            string themeTagPath = SimpleJsonReader.JoinPath(prefix, "themeTag");
            string themeTag = SimpleJsonReader.OptionalString(root, "themeTag", string.Empty, themeTagPath, sourceName) ?? string.Empty;
            RejectForbiddenChar(themeTag, themeTagPath, sourceName);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownStageKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on stage '{stageId}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return new StageDefinition(
                    stageId: stageId,
                    layerMin: layerMin,
                    layerMax: layerMax,
                    roomPoolIds: roomPoolIds,
                    difficultyScale: difficultyScale,
                    musicTag: musicTag,
                    themeTag: themeTag,
                    displayName: displayName,
                    description: description,
                    actId: actId,
                    schemaVersion: schemaVersion);
            }
            catch (ArgumentException ex)
            {
                throw new StageDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new StageDataValidationException(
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
