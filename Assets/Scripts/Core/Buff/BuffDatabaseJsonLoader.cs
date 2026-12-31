using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using StarGrid.Core.Combat;
using StarGrid.Core.Relic;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// Buff JSON 校验与加载异常（附带来源文件名与字段路径）。
    /// </summary>
    public sealed class BuffDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public BuffDataValidationException(string message, string fieldPath = "$", string sourceName = null)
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
    /// 纯 C#、零外部依赖的永久 Buff JSON 解析与加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件单 Buff 解析、批量命名文本加载与目录加载。
    /// </summary>
    public static class BuffDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 1;
        public const int SeriesBuffSchemaVersion = 2;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownBuffKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "buffId",
            "displayName",
            "effectType",
            "value",
            "description",
            "category",
            "scopeText",
            "maxStacks",
            "triggerTag",
            "parameterCap",
            "rarity"
        };

        private static readonly HashSet<string> KnownSeriesBuffKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "id",
            "displayName",
            "description",
            "seriesPoints",
            "tier",
            "sourceChannel",
            "allowInStandardPool",
            "sourceBuffIds",
            "drawbackDescription",
            "maxStacks",
            "triggerEffects",
            "costEffects"
        };

        private static readonly HashSet<string> KnownSeriesPointKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "series",
            "points"
        };

        private static readonly HashSet<string> KnownTriggerEffectKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "effectId",
            "isEnabled",
            "trigger",
            "targetScope",
            "effectType",
            "keywordToken",
            "value",
            "duration",
            "extraParams",
            "roundMin",
            "roundMax",
            "roundEquals",
            "maxTriggersPerRound",
            "maxTriggersPerBattle",
            "triggerSideFilter"
        };

        /// <summary>从单份 Buff JSON 文本严格解析并校验 <see cref="BuffDefinition"/>。</summary>
        public static BuffDefinition ParseBuffDefinition(string json, string sourceName = null)
        {
            return ParseBuffDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份 Buff JSON 文本解析并校验 <see cref="BuffDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static BuffDefinition ParseBuffDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new BuffDataValidationException("Buff JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                BuffDefinition definition = ParseBuffObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new BuffDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份 Buff JSON 解析器。</summary>
        public static bool TryParseBuffDefinition(
            string json,
            out BuffDefinition buff,
            out string error,
            string sourceName = null)
        {
            try
            {
                buff = ParseBuffDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (BuffDataValidationException ex)
            {
                buff = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                buff = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并校验只读 Buff 池。</summary>
        public static IReadOnlyList<BuffDefinition> LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并校验只读 Buff 池，同时返回全部非阻断诊断告警。
        /// </summary>
        public static IReadOnlyList<BuffDefinition> LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<BuffDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                BuffDefinition buff = ParseBuffDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(buff.BuffId))
                {
                    throw new BuffDataValidationException(
                        $"Duplicate buffId '{buff.BuffId}' detected in buff pool.",
                        "buffId",
                        entry.Key);
                }

                list.Add(buff);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return list.Count == 0 ? Array.Empty<BuffDefinition>() : Array.AsReadOnly(list.ToArray());
        }

        /// <summary>从本地目录读取全部 Buff JSON 文件并构建只读 Buff 池（按路径 Ordinal 排序）。</summary>
        public static IReadOnlyList<BuffDefinition> LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部 Buff JSON 文件并构建只读 Buff 池，同时输出诊断告警。</summary>
        public static IReadOnlyList<BuffDefinition> LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new BuffDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new BuffDataValidationException($"Buff directory not found: '{directoryPath}'.", "directoryPath");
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

        // ==================================================================
        // T60 新版系列共鸣 Buff（Schema v2）严格解析与目录加载 API
        // ==================================================================

        /// <summary>从单份系列 Buff JSON 文本严格解析并校验 Schema v2 <see cref="BuffDefinition"/>。</summary>
        public static BuffDefinition ParseSeriesBuffDefinition(string json, string sourceName = null)
        {
            return ParseSeriesBuffDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>从单份系列 Buff JSON 文本严格解析并校验 Schema v2 <see cref="BuffDefinition"/>，同时输出非阻断诊断告警。</summary>
        public static BuffDefinition ParseSeriesBuffDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new BuffDataValidationException("Series buff JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                BuffDefinition definition = ParseSeriesBuffObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new BuffDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份系列 Buff（Schema v2）JSON 解析器。</summary>
        public static bool TryParseSeriesBuffDefinition(
            string json,
            out BuffDefinition buff,
            out string error,
            string sourceName = null)
        {
            try
            {
                buff = ParseSeriesBuffDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (BuffDataValidationException ex)
            {
                buff = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                buff = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合严格加载 Schema v2 系列 Buff 列表。</summary>
        public static IReadOnlyList<BuffDefinition> LoadSeriesBuffsFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadSeriesBuffsFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合严格加载 Schema v2 系列 Buff 列表并输出诊断告警。</summary>
        public static IReadOnlyList<BuffDefinition> LoadSeriesBuffsFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<BuffDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                BuffDefinition buff = ParseSeriesBuffDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(buff.Id))
                {
                    throw new BuffDataValidationException(
                        $"Duplicate series buff id '{buff.Id}' detected.",
                        "id",
                        entry.Key);
                }

                list.Add(buff);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return list.Count == 0 ? Array.Empty<BuffDefinition>() : Array.AsReadOnly(list.ToArray());
        }

        /// <summary>从本地目录读取全部 Schema v2 系列 Buff JSON 文件（按路径 Ordinal 排序）。</summary>
        public static IReadOnlyList<BuffDefinition> LoadSeriesBuffsFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadSeriesBuffsFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部 Schema v2 系列 Buff JSON 文件并输出诊断告警。</summary>
        public static IReadOnlyList<BuffDefinition> LoadSeriesBuffsFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new BuffDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new BuffDataValidationException($"Series buff directory not found: '{directoryPath}'.", "directoryPath");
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

            return LoadSeriesBuffsFromNamedJsonTextsWithDiagnostics(namedTexts, out warnings);
        }

        private static BuffDefinition ParseSeriesBuffObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string schemaPath = SimpleJsonReader.JoinPath(prefix, "schemaVersion");
            int schemaVersion = SimpleJsonReader.RequireInt(root, "schemaVersion", schemaPath, sourceName);
            if (schemaVersion != SeriesBuffSchemaVersion)
            {
                throw new BuffDataValidationException(
                    $"Series buff requires schemaVersion == {SeriesBuffSchemaVersion}, got {schemaVersion}.",
                    schemaPath,
                    sourceName);
            }

            string idPath = SimpleJsonReader.JoinPath(prefix, "id");
            string id = SimpleJsonReader.RequireString(root, "id", idPath, sourceName).Trim();
            RejectForbiddenChar(id, idPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.OptionalString(root, "displayName", string.Empty, displayNamePath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            string descriptionPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.OptionalString(root, "description", string.Empty, descriptionPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(description, descriptionPath, sourceName);

            string drawbackPath = SimpleJsonReader.JoinPath(prefix, "drawbackDescription");
            string drawbackDescription = SimpleJsonReader.OptionalString(root, "drawbackDescription", string.Empty, drawbackPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(drawbackDescription, drawbackPath, sourceName);

            if (root.ContainsKey("passiveStatBonus"))
            {
                throw new BuffDataValidationException(
                    $"Series buff '{id}' forbids bare 'passiveStatBonus'; express effects via keyword-driven triggerEffects[].",
                    SimpleJsonReader.JoinPath(prefix, "passiveStatBonus"),
                    sourceName);
            }

            string seriesPointsPath = SimpleJsonReader.JoinPath(prefix, "seriesPoints");
            List<object> rawSeriesPoints = SimpleJsonReader.RequireArray(root, "seriesPoints", seriesPointsPath, sourceName);
            IReadOnlyList<BuffSeriesPoint> seriesPoints = ParseSeriesPoints(rawSeriesPoints, seriesPointsPath, sourceName, id, warnings);

            string tierPath = SimpleJsonReader.JoinPath(prefix, "tier");
            string rawTier = SimpleJsonReader.RequireString(root, "tier", tierPath, sourceName);
            RejectForbiddenChar(rawTier, tierPath, sourceName);
            if (!BuffTierHelper.TryParseStrict(rawTier, out BuffTier tier))
            {
                throw new BuffDataValidationException(
                    $"Invalid series buff tier '{rawTier}'. Expected one of: Star1, Star2, Star3Event, FusionEx.",
                    tierPath,
                    sourceName);
            }

            string channelPath = SimpleJsonReader.JoinPath(prefix, "sourceChannel");
            string rawChannel = SimpleJsonReader.RequireString(root, "sourceChannel", channelPath, sourceName);
            RejectForbiddenChar(rawChannel, channelPath, sourceName);
            if (!BuffSourceChannelHelper.TryParseStrict(rawChannel, out BuffSourceChannel sourceChannel))
            {
                throw new BuffDataValidationException(
                    $"Invalid sourceChannel '{rawChannel}'. Expected one of: StandardPool, Event, ShopFusion.",
                    channelPath,
                    sourceName);
            }

            string allowPoolPath = SimpleJsonReader.JoinPath(prefix, "allowInStandardPool");
            bool? allowInStandardPool = OptionalNullableBool(root, "allowInStandardPool", allowPoolPath, sourceName);
            bool effectiveAllowPool = allowInStandardPool ?? (sourceChannel == BuffSourceChannel.StandardPool);

            string maxStacksPath = SimpleJsonReader.JoinPath(prefix, "maxStacks");
            int maxStacks = SimpleJsonReader.OptionalInt(root, "maxStacks", 1, maxStacksPath, sourceName);
            if (maxStacks < 1)
            {
                throw new BuffDataValidationException(
                    $"Property 'maxStacks' must be >= 1, got {maxStacks}.",
                    maxStacksPath,
                    sourceName);
            }

            string sourceBuffIdsPath = SimpleJsonReader.JoinPath(prefix, "sourceBuffIds");
            IReadOnlyList<string> sourceBuffIds = ParseSourceBuffIds(root, sourceBuffIdsPath, sourceName, id);

            // 硬校验：事件独立 3★ 与融合 EX 约束
            int totalPoints = BuffResonanceCalculator.GetTotalPoints(seriesPoints);
            if (tier == BuffTier.Star3Event)
            {
                if (sourceChannel != BuffSourceChannel.Event)
                {
                    throw new BuffDataValidationException(
                        $"Star3Event buff '{id}' must declare sourceChannel 'Event', got '{sourceChannel}'.",
                        channelPath,
                        sourceName);
                }

                if (totalPoints != 2)
                {
                    throw new BuffDataValidationException(
                        $"Star3Event buff '{id}' (sourceChannel: Event) must have total seriesPoints == 2, got {totalPoints}.",
                        seriesPointsPath,
                        sourceName);
                }

                if (effectiveAllowPool)
                {
                    throw new BuffDataValidationException(
                        $"Star3Event buff '{id}' cannot set allowInStandardPool = true.",
                        allowPoolPath,
                        sourceName);
                }
            }
            else if (tier == BuffTier.FusionEx)
            {
                if (sourceChannel != BuffSourceChannel.ShopFusion)
                {
                    throw new BuffDataValidationException(
                        $"FusionEx buff '{id}' must declare sourceChannel 'ShopFusion', got '{sourceChannel}'.",
                        channelPath,
                        sourceName);
                }

                if (effectiveAllowPool)
                {
                    throw new BuffDataValidationException(
                        $"FusionEx buff '{id}' cannot enter standard pool (allowInStandardPool must be false).",
                        allowPoolPath,
                        sourceName);
                }

                if (sourceBuffIds.Count < 2)
                {
                    throw new BuffDataValidationException(
                        $"FusionEx buff '{id}' must specify at least 2 distinct sourceBuffIds.",
                        sourceBuffIdsPath,
                        sourceName);
                }
            }
            else
            {
                if (sourceChannel == BuffSourceChannel.ShopFusion)
                {
                    throw new BuffDataValidationException(
                        $"Buff '{id}' with tier '{tier}' cannot use sourceChannel 'ShopFusion'.",
                        channelPath,
                        sourceName);
                }

                if (sourceChannel == BuffSourceChannel.StandardPool && !effectiveAllowPool)
                {
                    throw new BuffDataValidationException(
                        $"StandardPool buff '{id}' cannot set allowInStandardPool = false.",
                        allowPoolPath,
                        sourceName);
                }

                if (sourceChannel == BuffSourceChannel.Event && effectiveAllowPool)
                {
                    throw new BuffDataValidationException(
                        $"Event channel buff '{id}' cannot set allowInStandardPool = true.",
                        allowPoolPath,
                        sourceName);
                }
            }

            string triggerEffectsPath = SimpleJsonReader.JoinPath(prefix, "triggerEffects");
            List<object> rawTriggerEffects = SimpleJsonReader.OptionalArray(root, "triggerEffects", triggerEffectsPath, sourceName);
            IReadOnlyList<RelicEffectEntry> triggerEffects = ParseEffectEntries(
                rawTriggerEffects,
                triggerEffectsPath,
                sourceName,
                id,
                warnings);

            string costEffectsPath = SimpleJsonReader.JoinPath(prefix, "costEffects");
            List<object> rawCostEffects = SimpleJsonReader.OptionalArray(root, "costEffects", costEffectsPath, sourceName);
            IReadOnlyList<RelicEffectEntry> costEffects = ParseEffectEntries(
                rawCostEffects,
                costEffectsPath,
                sourceName,
                id,
                warnings);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownSeriesBuffKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on series buff '{id}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return BuffDefinition.CreateSeriesBuff(
                    id: id,
                    seriesPoints: seriesPoints,
                    tier: tier,
                    sourceChannel: sourceChannel,
                    triggerEffects: triggerEffects,
                    allowInStandardPool: effectiveAllowPool,
                    sourceBuffIds: sourceBuffIds,
                    displayName: displayName,
                    description: description,
                    drawbackDescription: drawbackDescription,
                    costEffects: costEffects,
                    maxStacks: maxStacks);
            }
            catch (ArgumentException ex)
            {
                throw new BuffDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static IReadOnlyList<BuffSeriesPoint> ParseSeriesPoints(
            List<object> rawArray,
            string prefix,
            string sourceName,
            string buffId,
            List<string> warnings)
        {
            if (rawArray == null || rawArray.Count == 0)
            {
                throw new BuffDataValidationException(
                    $"Series buff '{buffId}' must contain at least one entry in 'seriesPoints'.",
                    prefix,
                    sourceName);
            }

            var list = new List<BuffSeriesPoint>(rawArray.Count);
            var seenSeries = new HashSet<BuffSeries>();

            for (int i = 0; i < rawArray.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> obj = SimpleJsonReader.RequireObject(rawArray[i], itemPath, sourceName);

                string seriesPath = SimpleJsonReader.JoinPath(itemPath, "series");
                string rawSeries = SimpleJsonReader.RequireString(obj, "series", seriesPath, sourceName);
                RejectForbiddenChar(rawSeries, seriesPath, sourceName);

                if (!BuffSeriesHelper.TryParseStrict(rawSeries, out BuffSeries series))
                {
                    throw new BuffDataValidationException(
                        $"Invalid BuffSeries '{rawSeries}' in seriesPoints[{i}]. Expected one of: Collapse, Corrosion, FrostMirror, Bastion, OrbitShift, Resonance, TwinStar, Starfall, Void (None and numeric indices are forbidden).",
                        seriesPath,
                        sourceName);
                }

                if (!seenSeries.Add(series))
                {
                    throw new BuffDataValidationException(
                        $"Duplicate BuffSeries '{series}' in seriesPoints on buff '{buffId}'.",
                        seriesPath,
                        sourceName);
                }

                string pointsPath = SimpleJsonReader.JoinPath(itemPath, "points");
                int points = SimpleJsonReader.RequireInt(obj, "points", pointsPath, sourceName);
                if (points <= 0)
                {
                    throw new BuffDataValidationException(
                        $"Property 'points' in seriesPoints[{i}] must be > 0, got {points}.",
                        pointsPath,
                        sourceName);
                }

                foreach (KeyValuePair<string, object> kv in obj)
                {
                    if (!KnownSeriesPointKeys.Contains(kv.Key))
                    {
                        AddWarning(
                            warnings,
                            sourceName,
                            SimpleJsonReader.JoinPath(itemPath, kv.Key),
                            $"Unknown extension property '{kv.Key}' in seriesPoints[{i}] on buff '{buffId}'; ignored.");
                    }
                }

                list.Add(new BuffSeriesPoint(series, points));
            }

            return Array.AsReadOnly(list.ToArray());
        }

        private static IReadOnlyList<string> ParseSourceBuffIds(
            Dictionary<string, object> root,
            string path,
            string sourceName,
            string buffId)
        {
            List<object> rawArray = SimpleJsonReader.OptionalArray(root, "sourceBuffIds", path, sourceName);
            if (rawArray == null || rawArray.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(rawArray.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawArray.Count; i++)
            {
                string itemPath = $"{path}[{i}]";
                if (!(rawArray[i] is string raw) || string.IsNullOrWhiteSpace(raw))
                {
                    throw new BuffDataValidationException(
                        $"sourceBuffIds[{i}] on buff '{buffId}' must be a non-empty string.",
                        itemPath,
                        sourceName);
                }

                string trimmed = raw.Trim();
                RejectForbiddenChar(trimmed, itemPath, sourceName);

                if (StringComparer.Ordinal.Equals(trimmed, buffId))
                {
                    throw new BuffDataValidationException(
                        $"sourceBuffIds[{i}] on buff '{buffId}' cannot reference itself.",
                        itemPath,
                        sourceName);
                }

                if (!seen.Add(trimmed))
                {
                    throw new BuffDataValidationException(
                        $"Duplicate sourceBuffId '{trimmed}' on buff '{buffId}'.",
                        itemPath,
                        sourceName);
                }

                list.Add(trimmed);
            }

            return Array.AsReadOnly(list.ToArray());
        }

        private static IReadOnlyList<RelicEffectEntry> ParseEffectEntries(
            List<object> rawArray,
            string prefix,
            string sourceName,
            string buffId,
            List<string> warnings)
        {
            if (rawArray == null || rawArray.Count == 0)
            {
                return Array.Empty<RelicEffectEntry>();
            }

            var entries = new List<RelicEffectEntry>(rawArray.Count);
            var seenEffectIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < rawArray.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> obj = SimpleJsonReader.RequireObject(rawArray[i], itemPath, sourceName);

                string effectIdPath = SimpleJsonReader.JoinPath(itemPath, "effectId");
                string effectId = SimpleJsonReader.RequireString(obj, "effectId", effectIdPath, sourceName).Trim();
                RejectForbiddenChar(effectId, effectIdPath, sourceName);

                if (!seenEffectIds.Add(effectId))
                {
                    throw new BuffDataValidationException(
                        $"Duplicate effectId '{effectId}' in '{prefix}' on buff '{buffId}'.",
                        effectIdPath,
                        sourceName);
                }

                bool isEnabled = SimpleJsonReader.OptionalBool(
                    obj,
                    "isEnabled",
                    true,
                    SimpleJsonReader.JoinPath(itemPath, "isEnabled"),
                    sourceName);

                string triggerPath = SimpleJsonReader.JoinPath(itemPath, "trigger");
                string rawTrigger = SimpleJsonReader.OptionalString(obj, "trigger", null, triggerPath, sourceName);
                RejectForbiddenChar(rawTrigger, triggerPath, sourceName);
                CombatTriggerTiming trigger = CombatTriggerTimingHelper.ParseOrCustom(rawTrigger, out string triggerWarning);
                if (!string.IsNullOrEmpty(triggerWarning))
                {
                    AddWarning(warnings, sourceName, triggerPath, $"Buff '{buffId}' effect '{effectId}': {triggerWarning}");
                }

                string targetScopePath = SimpleJsonReader.JoinPath(itemPath, "targetScope");
                string rawTargetScope = SimpleJsonReader.OptionalString(obj, "targetScope", null, targetScopePath, sourceName);
                RejectForbiddenChar(rawTargetScope, targetScopePath, sourceName);
                CombatTargetSelector targetScope = CombatTargetSelectorHelper.ParseOrCustom(rawTargetScope, out string targetWarning);
                if (!string.IsNullOrEmpty(targetWarning))
                {
                    AddWarning(warnings, sourceName, targetScopePath, $"Buff '{buffId}' effect '{effectId}': {targetWarning}");
                }

                string effectTypePath = SimpleJsonReader.JoinPath(itemPath, "effectType");
                string rawEffectType = SimpleJsonReader.OptionalString(obj, "effectType", null, effectTypePath, sourceName);
                RejectForbiddenChar(rawEffectType, effectTypePath, sourceName);
                RelicEffectType effectType = RelicEffectTypeHelper.ParseOrCustom(rawEffectType, out string effectTypeWarning);
                if (!string.IsNullOrEmpty(effectTypeWarning))
                {
                    AddWarning(warnings, sourceName, effectTypePath, $"Buff '{buffId}' effect '{effectId}': {effectTypeWarning}");
                }

                string keywordTokenPath = SimpleJsonReader.JoinPath(itemPath, "keywordToken");
                string keywordToken = SimpleJsonReader.OptionalString(obj, "keywordToken", string.Empty, keywordTokenPath, sourceName);
                RejectForbiddenChar(keywordToken, keywordTokenPath, sourceName);

                string valuePath = SimpleJsonReader.JoinPath(itemPath, "value");
                double? value = SimpleJsonReader.OptionalNullableDouble(obj, "value", valuePath, sourceName);
                if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
                {
                    throw new BuffDataValidationException(
                        $"Property 'value' on effect '{effectId}' must be a finite number.",
                        valuePath,
                        sourceName);
                }

                string durationPath = SimpleJsonReader.JoinPath(itemPath, "duration");
                int? duration = SimpleJsonReader.OptionalNullableInt(obj, "duration", durationPath, sourceName);
                if (duration.HasValue && duration.Value < 0)
                {
                    throw new BuffDataValidationException(
                        $"Property 'duration' on effect '{effectId}' must be >= 0, got {duration.Value}.",
                        durationPath,
                        sourceName);
                }

                string extraParamsPath = SimpleJsonReader.JoinPath(itemPath, "extraParams");
                Dictionary<string, object> rawExtraParams = SimpleJsonReader.OptionalObject(obj, "extraParams", extraParamsPath, sourceName);
                Dictionary<string, string> extraParams = null;
                if (rawExtraParams != null && rawExtraParams.Count > 0)
                {
                    extraParams = new Dictionary<string, string>(rawExtraParams.Count, StringComparer.Ordinal);
                    foreach (KeyValuePair<string, object> kv in rawExtraParams)
                    {
                        string paramPath = SimpleJsonReader.JoinPath(extraParamsPath, kv.Key);
                        string stringified = SimpleJsonReader.StringifyValue(kv.Value);
                        RejectForbiddenChar(kv.Key, paramPath, sourceName);
                        RejectForbiddenChar(stringified, paramPath, sourceName);
                        extraParams[kv.Key] = stringified;
                    }
                }

                string roundMinPath = SimpleJsonReader.JoinPath(itemPath, "roundMin");
                int? roundMin = SimpleJsonReader.OptionalNullableInt(obj, "roundMin", roundMinPath, sourceName);
                if (roundMin.HasValue && roundMin.Value < 1)
                {
                    throw new BuffDataValidationException(
                        $"Property 'roundMin' on effect '{effectId}' must be >= 1, got {roundMin.Value}.",
                        roundMinPath,
                        sourceName);
                }

                string roundMaxPath = SimpleJsonReader.JoinPath(itemPath, "roundMax");
                int? roundMax = SimpleJsonReader.OptionalNullableInt(obj, "roundMax", roundMaxPath, sourceName);
                if (roundMax.HasValue && roundMax.Value < 1)
                {
                    throw new BuffDataValidationException(
                        $"Property 'roundMax' on effect '{effectId}' must be >= 1, got {roundMax.Value}.",
                        roundMaxPath,
                        sourceName);
                }

                if (roundMin.HasValue && roundMax.HasValue && roundMin.Value > roundMax.Value)
                {
                    throw new BuffDataValidationException(
                        $"Property 'roundMin' ({roundMin.Value}) cannot exceed 'roundMax' ({roundMax.Value}) on effect '{effectId}'.",
                        roundMinPath,
                        sourceName);
                }

                string roundEqualsPath = SimpleJsonReader.JoinPath(itemPath, "roundEquals");
                int? roundEquals = SimpleJsonReader.OptionalNullableInt(obj, "roundEquals", roundEqualsPath, sourceName);
                if (roundEquals.HasValue && roundEquals.Value < 1)
                {
                    throw new BuffDataValidationException(
                        $"Property 'roundEquals' on effect '{effectId}' must be >= 1, got {roundEquals.Value}.",
                        roundEqualsPath,
                        sourceName);
                }

                string maxTriggersPerRoundPath = SimpleJsonReader.JoinPath(itemPath, "maxTriggersPerRound");
                int? maxTriggersPerRound = SimpleJsonReader.OptionalNullableInt(obj, "maxTriggersPerRound", maxTriggersPerRoundPath, sourceName);
                if (maxTriggersPerRound.HasValue && maxTriggersPerRound.Value < 0)
                {
                    throw new BuffDataValidationException(
                        $"Property 'maxTriggersPerRound' on effect '{effectId}' must be >= 0, got {maxTriggersPerRound.Value}.",
                        maxTriggersPerRoundPath,
                        sourceName);
                }

                string maxTriggersPerBattlePath = SimpleJsonReader.JoinPath(itemPath, "maxTriggersPerBattle");
                int? maxTriggersPerBattle = SimpleJsonReader.OptionalNullableInt(obj, "maxTriggersPerBattle", maxTriggersPerBattlePath, sourceName);
                if (maxTriggersPerBattle.HasValue && maxTriggersPerBattle.Value < 0)
                {
                    throw new BuffDataValidationException(
                        $"Property 'maxTriggersPerBattle' on effect '{effectId}' must be >= 0, got {maxTriggersPerBattle.Value}.",
                        maxTriggersPerBattlePath,
                        sourceName);
                }

                string triggerSideFilterPath = SimpleJsonReader.JoinPath(itemPath, "triggerSideFilter");
                string triggerSideFilter = SimpleJsonReader.OptionalString(obj, "triggerSideFilter", null, triggerSideFilterPath, sourceName);
                RejectForbiddenChar(triggerSideFilter, triggerSideFilterPath, sourceName);

                foreach (KeyValuePair<string, object> kv in obj)
                {
                    if (!KnownTriggerEffectKeys.Contains(kv.Key))
                    {
                        AddWarning(
                            warnings,
                            sourceName,
                            SimpleJsonReader.JoinPath(itemPath, kv.Key),
                            $"Unknown extension property '{kv.Key}' on effect '{effectId}' of buff '{buffId}'; ignored for forward compatibility.");
                    }
                }

                try
                {
                    entries.Add(new RelicEffectEntry(
                        effectId: effectId,
                        trigger: trigger,
                        targetScope: targetScope,
                        effectType: effectType,
                        isEnabled: isEnabled,
                        rawTrigger: rawTrigger,
                        rawTargetScope: rawTargetScope,
                        rawEffectType: rawEffectType,
                        keywordToken: keywordToken,
                        value: value,
                        duration: duration,
                        extraParams: extraParams,
                        roundMin: roundMin,
                        roundMax: roundMax,
                        roundEquals: roundEquals,
                        maxTriggersPerRound: maxTriggersPerRound,
                        maxTriggersPerBattle: maxTriggersPerBattle,
                        triggerSideFilter: triggerSideFilter));
                }
                catch (ArgumentException ex)
                {
                    throw new BuffDataValidationException(ex.Message, itemPath, sourceName);
                }
            }

            return Array.AsReadOnly(entries.ToArray());
        }

        private static bool? OptionalNullableBool(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is bool b)
            {
                return b;
            }

            throw new BuffDataValidationException($"Property '{key}' must be a boolean.", path, sourceName);
        }

        private static BuffDefinition ParseBuffObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            int schemaVersion = SimpleJsonReader.OptionalInt(
                root,
                "schemaVersion",
                CurrentSchemaVersion,
                SimpleJsonReader.JoinPath(prefix, "schemaVersion"),
                sourceName);

            if (schemaVersion < 1)
            {
                throw new BuffDataValidationException(
                    $"Property 'schemaVersion' must be >= 1, got {schemaVersion}.",
                    SimpleJsonReader.JoinPath(prefix, "schemaVersion"),
                    sourceName);
            }

            if (schemaVersion == SeriesBuffSchemaVersion)
            {
                return ParseSeriesBuffObject(root, prefix, sourceName, warnings);
            }

            if (schemaVersion > CurrentSchemaVersion)
            {
                AddWarning(
                    warnings,
                    sourceName,
                    SimpleJsonReader.JoinPath(prefix, "schemaVersion"),
                    $"Buff schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string buffIdPath = SimpleJsonReader.JoinPath(prefix, "buffId");
            string buffId = SimpleJsonReader.RequireString(root, "buffId", buffIdPath, sourceName).Trim();
            RejectForbiddenChar(buffId, buffIdPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.RequireString(root, "displayName", displayNamePath, sourceName).Trim();
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            BuffEffectType effectType = SimpleJsonReader.RequireEnum<BuffEffectType>(
                root,
                "effectType",
                SimpleJsonReader.JoinPath(prefix, "effectType"),
                sourceName);

            double value = SimpleJsonReader.RequireDouble(
                root,
                "value",
                SimpleJsonReader.JoinPath(prefix, "value"),
                sourceName);

            string descriptionPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.OptionalString(root, "description", string.Empty, descriptionPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(description, descriptionPath, sourceName);

            BuffCategory category = SimpleJsonReader.OptionalEnum(
                root,
                "category",
                InferDefaultCategory(effectType),
                SimpleJsonReader.JoinPath(prefix, "category"),
                sourceName);

            string scopeTextPath = SimpleJsonReader.JoinPath(prefix, "scopeText");
            string scopeText = SimpleJsonReader.OptionalString(root, "scopeText", string.Empty, scopeTextPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(scopeText, scopeTextPath, sourceName);

            string maxStacksPath = SimpleJsonReader.JoinPath(prefix, "maxStacks");
            int maxStacks = SimpleJsonReader.OptionalInt(root, "maxStacks", 1, maxStacksPath, sourceName);
            if (maxStacks < 1)
            {
                throw new BuffDataValidationException(
                    $"Property 'maxStacks' must be >= 1, got {maxStacks}.",
                    maxStacksPath,
                    sourceName);
            }

            string triggerTagPath = SimpleJsonReader.JoinPath(prefix, "triggerTag");
            string triggerTag = SimpleJsonReader.OptionalString(root, "triggerTag", string.Empty, triggerTagPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(triggerTag, triggerTagPath, sourceName);

            string parameterCapPath = SimpleJsonReader.JoinPath(prefix, "parameterCap");
            int parameterCap = SimpleJsonReader.OptionalInt(root, "parameterCap", 0, parameterCapPath, sourceName);
            if (parameterCap < 0)
            {
                throw new BuffDataValidationException(
                    $"Property 'parameterCap' must be >= 0, got {parameterCap}.",
                    parameterCapPath,
                    sourceName);
            }

            RarityTier rarity = OptionalRarity(
                root,
                "rarity",
                RarityTier.OneStar,
                SimpleJsonReader.JoinPath(prefix, "rarity"),
                sourceName);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownBuffKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on buff '{buffId}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return new BuffDefinition(
                    buffId: buffId,
                    displayName: displayName,
                    effectType: effectType,
                    value: value,
                    description: description,
                    category: category,
                    scopeText: scopeText,
                    maxStacks: maxStacks,
                    triggerTag: triggerTag,
                    parameterCap: parameterCap,
                    rarity: rarity);
            }
            catch (ArgumentException ex)
            {
                throw new BuffDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static RarityTier OptionalRarity(
            Dictionary<string, object> obj,
            string key,
            RarityTier defaultValue,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (raw is string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return defaultValue;
                }

                if (Enum.TryParse(text.Trim(), ignoreCase: true, out RarityTier parsed)
                    && Enum.IsDefined(typeof(RarityTier), parsed))
                {
                    return parsed;
                }

                throw new BuffDataValidationException($"Invalid RarityTier value '{text}'.", path, sourceName);
            }

            if (raw is JsonNumber num && num.IsInteger
                && int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal))
            {
                var cast = (RarityTier)intVal;
                if (Enum.IsDefined(typeof(RarityTier), cast))
                {
                    return cast;
                }
            }

            throw new BuffDataValidationException(
                $"Property '{key}' must be a valid RarityTier string (OneStar/TwoStar/ThreeStar) or integer (1/2/3).",
                path,
                sourceName);
        }

        private static BuffCategory InferDefaultCategory(BuffEffectType effectType)
        {
            switch (effectType)
            {
                case BuffEffectType.AdjacentDefenseFlat:
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                case BuffEffectType.BackRowAttackFlat:
                    return BuffCategory.FormationSynergy;

                case BuffEffectType.FirstMoverStrikeBonus:
                case BuffEffectType.LowHpGuardReduction:
                case BuffEffectType.LowHpCounterAttackBonus:
                case BuffEffectType.RoundStartRegenFlat:
                    return BuffCategory.ConditionalRhythm;

                case BuffEffectType.ArmorPierceFlat:
                case BuffEffectType.BattleFervorPerHit:
                    return BuffCategory.ArmorBreakFervor;

                default:
                    return BuffCategory.BaseStat;
            }
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new BuffDataValidationException(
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
