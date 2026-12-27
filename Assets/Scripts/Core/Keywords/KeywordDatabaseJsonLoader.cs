using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 词条 JSON 校验与加载异常（附带来源文件名与字段路径）。
    /// </summary>
    public sealed class KeywordDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public KeywordDataValidationException(string message, string fieldPath = "$", string sourceName = null)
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
    /// 纯 C#、零外部依赖的词条 JSON 解析与加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件单词条解析、批量命名文本加载与目录加载。
    /// </summary>
    public static class KeywordDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 1;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownKeywordKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "id",
            "displayName",
            "category",
            "shortDescription",
            "isStackable",
            "relatedKeywordIds",
            "valueDescriptionTemplate",
            "isCharacterExclusive"
        };

        /// <summary>从单份词条 JSON 文本严格解析并校验 <see cref="KeywordDefinition"/>。</summary>
        public static KeywordDefinition ParseKeywordDefinition(string json, string sourceName = null)
        {
            return ParseKeywordDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份词条 JSON 文本解析并校验 <see cref="KeywordDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static KeywordDefinition ParseKeywordDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new KeywordDataValidationException("Keyword JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                KeywordDefinition definition = ParseKeywordObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new KeywordDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份词条 JSON 解析器。</summary>
        public static bool TryParseKeywordDefinition(
            string json,
            out KeywordDefinition definition,
            out string error,
            string sourceName = null)
        {
            try
            {
                definition = ParseKeywordDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (KeywordDataValidationException ex)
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

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="KeywordCatalog"/>。</summary>
        public static KeywordCatalog LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="KeywordCatalog"/>，同时返回全部非阻断诊断告警。
        /// </summary>
        public static KeywordCatalog LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<KeywordDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                KeywordDefinition definition = ParseKeywordDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(definition.Id))
                {
                    throw new KeywordDataValidationException(
                        $"Duplicate keyword id '{definition.Id}' detected in keyword catalog.",
                        "id",
                        entry.Key);
                }

                if (!seenNames.Add(definition.DisplayName))
                {
                    throw new KeywordDataValidationException(
                        $"Duplicate keyword displayName '{definition.DisplayName}' detected in keyword catalog.",
                        "displayName",
                        entry.Key);
                }

                list.Add(definition);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new KeywordCatalog(list);
        }

        /// <summary>从本地目录读取全部词条 JSON 文件并构建 <see cref="KeywordCatalog"/>（按路径 Ordinal 排序）。</summary>
        public static KeywordCatalog LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部词条 JSON 文件并构建 <see cref="KeywordCatalog"/>，同时输出诊断告警。</summary>
        public static KeywordCatalog LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new KeywordDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new KeywordDataValidationException($"Keyword directory not found: '{directoryPath}'.", "directoryPath");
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

        private static KeywordDefinition ParseKeywordObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string schemaVersionPath = SimpleJsonReader.JoinPath(prefix, "schemaVersion");
            int schemaVersion = SimpleJsonReader.OptionalInt(
                root,
                "schemaVersion",
                CurrentSchemaVersion,
                schemaVersionPath,
                sourceName);

            if (schemaVersion < 1)
            {
                throw new KeywordDataValidationException(
                    $"Property 'schemaVersion' must be >= 1, got {schemaVersion}.",
                    schemaVersionPath,
                    sourceName);
            }

            if (schemaVersion > CurrentSchemaVersion)
            {
                AddWarning(
                    warnings,
                    sourceName,
                    schemaVersionPath,
                    $"Keyword schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string idPath = SimpleJsonReader.JoinPath(prefix, "id");
            string id = SimpleJsonReader.RequireString(root, "id", idPath, sourceName).Trim();
            RejectForbiddenChar(id, idPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.RequireString(root, "displayName", displayNamePath, sourceName).Trim();
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            string categoryPath = SimpleJsonReader.JoinPath(prefix, "category");
            KeywordCategory category = SimpleJsonReader.RequireEnum<KeywordCategory>(
                root,
                "category",
                categoryPath,
                sourceName);

            string shortDescriptionPath = SimpleJsonReader.JoinPath(prefix, "shortDescription");
            string shortDescription = SimpleJsonReader.RequireString(
                root,
                "shortDescription",
                shortDescriptionPath,
                sourceName).Trim();
            RejectForbiddenChar(shortDescription, shortDescriptionPath, sourceName);

            bool isStackable = SimpleJsonReader.OptionalBool(
                root,
                "isStackable",
                false,
                SimpleJsonReader.JoinPath(prefix, "isStackable"),
                sourceName);

            string relatedPath = SimpleJsonReader.JoinPath(prefix, "relatedKeywordIds");
            IReadOnlyList<string> relatedKeywordIds = SimpleJsonReader.OptionalStringList(
                root,
                "relatedKeywordIds",
                relatedPath,
                sourceName);
            for (int i = 0; i < relatedKeywordIds.Count; i++)
            {
                RejectForbiddenChar(relatedKeywordIds[i], $"{relatedPath}[{i}]", sourceName);
            }

            string templatePath = SimpleJsonReader.JoinPath(prefix, "valueDescriptionTemplate");
            string valueDescriptionTemplate = SimpleJsonReader.OptionalString(
                root,
                "valueDescriptionTemplate",
                string.Empty,
                templatePath,
                sourceName) ?? string.Empty;
            RejectForbiddenChar(valueDescriptionTemplate, templatePath, sourceName);

            bool isCharacterExclusive = SimpleJsonReader.OptionalBool(
                root,
                "isCharacterExclusive",
                false,
                SimpleJsonReader.JoinPath(prefix, "isCharacterExclusive"),
                sourceName);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownKeywordKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on keyword '{id}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return new KeywordDefinition(
                    id: id,
                    displayName: displayName,
                    category: category,
                    shortDescription: shortDescription,
                    isStackable: isStackable,
                    relatedKeywordIds: relatedKeywordIds,
                    valueDescriptionTemplate: valueDescriptionTemplate,
                    isCharacterExclusive: isCharacterExclusive);
            }
            catch (ArgumentException ex)
            {
                throw new KeywordDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new KeywordDataValidationException(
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
