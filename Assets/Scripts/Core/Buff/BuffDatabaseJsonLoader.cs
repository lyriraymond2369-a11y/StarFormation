using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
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
