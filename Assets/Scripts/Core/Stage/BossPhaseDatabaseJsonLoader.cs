using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using StarGrid.Core.Config;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// Boss 阶段配置档 JSON 校验与加载异常（附带来源文件名与字段路径）。
    /// </summary>
    public sealed class BossPhaseDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public BossPhaseDataValidationException(string message, string fieldPath = "$", string sourceName = null)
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
    /// 纯 C#、零外部依赖的 Boss 阶段配置档 JSON 解析与加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件配置档解析、批量命名文本加载与目录加载。
    /// </summary>
    public static class BossPhaseDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 1;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownProfileKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "profileId",
            "displayName",
            "description",
            "phaseConfig"
        };

        private static readonly HashSet<string> KnownPhaseConfigKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "bossUnitId",
            "phase1MinHpRatio",
            "phase2MinHpRatio",
            "phase2DodgeOnEvenRounds",
            "overloadStacksPerRound",
            "overloadDamageRatioPerStack",
            "transitionMode"
        };

        /// <summary>从单份 Boss 阶段配置档 JSON 文本严格解析并校验 <see cref="BossPhaseProfileDefinition"/>。</summary>
        public static BossPhaseProfileDefinition ParseBossPhaseProfile(string json, string sourceName = null)
        {
            return ParseBossPhaseProfileWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份 Boss 阶段配置档 JSON 文本解析并校验 <see cref="BossPhaseProfileDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static BossPhaseProfileDefinition ParseBossPhaseProfileWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new BossPhaseDataValidationException(
                    "BossPhaseProfile JSON cannot be null or whitespace.",
                    "$",
                    sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                BossPhaseProfileDefinition profile = ParseProfileObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return profile;
            }
            catch (JsonReadException ex)
            {
                throw new BossPhaseDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份 Boss 阶段配置档 JSON 解析器。</summary>
        public static bool TryParseBossPhaseProfile(
            string json,
            out BossPhaseProfileDefinition profile,
            out string error,
            string sourceName = null)
        {
            try
            {
                profile = ParseBossPhaseProfile(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (BossPhaseDataValidationException ex)
            {
                profile = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                profile = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="BossPhaseProfileCatalog"/>。</summary>
        public static BossPhaseProfileCatalog LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="BossPhaseProfileCatalog"/>，同时返回全部非阻断诊断告警。
        /// </summary>
        public static BossPhaseProfileCatalog LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<BossPhaseProfileDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                BossPhaseProfileDefinition profile = ParseBossPhaseProfileWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(profile.ProfileId))
                {
                    throw new BossPhaseDataValidationException(
                        $"Duplicate profileId '{profile.ProfileId}' detected in boss phase profile catalog.",
                        "profileId",
                        entry.Key);
                }

                list.Add(profile);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new BossPhaseProfileCatalog(list);
        }

        /// <summary>从本地目录读取全部 Boss 阶段配置档 JSON 文件并构建 <see cref="BossPhaseProfileCatalog"/>（按路径 Ordinal 排序）。</summary>
        public static BossPhaseProfileCatalog LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部 Boss 阶段配置档 JSON 文件并构建 <see cref="BossPhaseProfileCatalog"/>，同时输出诊断告警。</summary>
        public static BossPhaseProfileCatalog LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new BossPhaseDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new BossPhaseDataValidationException(
                    $"BossPhase directory not found: '{directoryPath}'.",
                    "directoryPath");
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

        private static BossPhaseProfileDefinition ParseProfileObject(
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
                throw new BossPhaseDataValidationException(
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
                    $"BossPhaseProfile schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string profileIdPath = SimpleJsonReader.JoinPath(prefix, "profileId");
            string profileId = SimpleJsonReader.RequireString(root, "profileId", profileIdPath, sourceName).Trim();
            RejectForbiddenChar(profileId, profileIdPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.RequireString(root, "displayName", displayNamePath, sourceName).Trim();
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            string descriptionPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.OptionalString(root, "description", string.Empty, descriptionPath, sourceName)
                ?? string.Empty;
            RejectForbiddenChar(description, descriptionPath, sourceName);

            string phaseConfigPath = SimpleJsonReader.JoinPath(prefix, "phaseConfig");
            Dictionary<string, object> phaseObj = SimpleJsonReader.RequireObject(
                root,
                "phaseConfig",
                phaseConfigPath,
                sourceName);

            BossPhaseConfigDto phaseConfig = ParsePhaseConfigObject(
                phaseObj,
                profileId,
                phaseConfigPath,
                sourceName,
                warnings);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownProfileKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on boss phase profile '{profileId}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return new BossPhaseProfileDefinition(
                    profileId: profileId,
                    displayName: displayName,
                    description: description,
                    phaseConfig: phaseConfig);
            }
            catch (ArgumentException ex)
            {
                throw new BossPhaseDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static BossPhaseConfigDto ParsePhaseConfigObject(
            Dictionary<string, object> phaseObj,
            string fallbackBossUnitId,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string bossUnitIdPath = SimpleJsonReader.JoinPath(prefix, "bossUnitId");
            string rawBossUnitId = SimpleJsonReader.OptionalString(phaseObj, "bossUnitId", null, bossUnitIdPath, sourceName);
            string bossUnitId = string.IsNullOrWhiteSpace(rawBossUnitId)
                ? fallbackBossUnitId
                : rawBossUnitId.Trim();
            RejectForbiddenChar(bossUnitId, bossUnitIdPath, sourceName);

            string phase1Path = SimpleJsonReader.JoinPath(prefix, "phase1MinHpRatio");
            double phase1MinHpRatio = SimpleJsonReader.RequireDouble(phaseObj, "phase1MinHpRatio", phase1Path, sourceName);
            if (phase1MinHpRatio <= 0.0 || phase1MinHpRatio >= 1.0)
            {
                throw new BossPhaseDataValidationException(
                    $"Property 'phase1MinHpRatio' must be in (0, 1), got {phase1MinHpRatio}.",
                    phase1Path,
                    sourceName);
            }

            string phase2Path = SimpleJsonReader.JoinPath(prefix, "phase2MinHpRatio");
            double phase2MinHpRatio = SimpleJsonReader.RequireDouble(phaseObj, "phase2MinHpRatio", phase2Path, sourceName);
            if (phase2MinHpRatio <= 0.0 || phase2MinHpRatio >= 1.0)
            {
                throw new BossPhaseDataValidationException(
                    $"Property 'phase2MinHpRatio' must be in (0, 1), got {phase2MinHpRatio}.",
                    phase2Path,
                    sourceName);
            }

            if (phase2MinHpRatio >= phase1MinHpRatio)
            {
                throw new BossPhaseDataValidationException(
                    $"Property 'phase2MinHpRatio' ({phase2MinHpRatio}) must be strictly less than 'phase1MinHpRatio' ({phase1MinHpRatio}).",
                    phase2Path,
                    sourceName);
            }

            bool phase2DodgeOnEvenRounds = SimpleJsonReader.OptionalBool(
                phaseObj,
                "phase2DodgeOnEvenRounds",
                DefaultConfigSnapshot.DefaultPhase2DodgeOnEvenRounds,
                SimpleJsonReader.JoinPath(prefix, "phase2DodgeOnEvenRounds"),
                sourceName);

            string stacksPath = SimpleJsonReader.JoinPath(prefix, "overloadStacksPerRound");
            int overloadStacksPerRound = SimpleJsonReader.OptionalInt(
                phaseObj,
                "overloadStacksPerRound",
                DefaultConfigSnapshot.DefaultOverloadStacksPerRound,
                stacksPath,
                sourceName);

            if (overloadStacksPerRound < 0)
            {
                throw new BossPhaseDataValidationException(
                    $"Property 'overloadStacksPerRound' cannot be negative, got {overloadStacksPerRound}.",
                    stacksPath,
                    sourceName);
            }

            string ratioPath = SimpleJsonReader.JoinPath(prefix, "overloadDamageRatioPerStack");
            double overloadDamageRatioPerStack = SimpleJsonReader.OptionalDouble(
                phaseObj,
                "overloadDamageRatioPerStack",
                DefaultConfigSnapshot.DefaultOverloadDamageRatioPerStack,
                ratioPath,
                sourceName);

            if (overloadDamageRatioPerStack < 0.0 || double.IsNaN(overloadDamageRatioPerStack) || double.IsInfinity(overloadDamageRatioPerStack))
            {
                throw new BossPhaseDataValidationException(
                    $"Property 'overloadDamageRatioPerStack' must be a finite number >= 0, got {overloadDamageRatioPerStack}.",
                    ratioPath,
                    sourceName);
            }

            string transitionModePath = SimpleJsonReader.JoinPath(prefix, "transitionMode");
            string rawTransitionMode = SimpleJsonReader.OptionalString(
                phaseObj,
                "transitionMode",
                null,
                transitionModePath,
                sourceName);
            BossPhaseTransitionMode transitionMode = BossPhaseTransitionMode.HpRatio;
            if (!string.IsNullOrWhiteSpace(rawTransitionMode))
            {
                if (!Enum.TryParse(rawTransitionMode.Trim(), ignoreCase: true, out transitionMode)
                    || !Enum.IsDefined(typeof(BossPhaseTransitionMode), transitionMode))
                {
                    throw new BossPhaseDataValidationException(
                        $"Property 'transitionMode' has unsupported value '{rawTransitionMode}'.",
                        transitionModePath,
                        sourceName);
                }
            }

            foreach (KeyValuePair<string, object> kv in phaseObj)
            {
                if (!KnownPhaseConfigKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on phaseConfig; ignored for forward compatibility.");
                }
            }

            try
            {
                return new BossPhaseConfigDto(
                    bossUnitId: bossUnitId,
                    phase1MinHpRatio: phase1MinHpRatio,
                    phase2MinHpRatio: phase2MinHpRatio,
                    phase2DodgeOnEvenRounds: phase2DodgeOnEvenRounds,
                    overloadStacksPerRound: overloadStacksPerRound,
                    overloadDamageRatioPerStack: overloadDamageRatioPerStack,
                    transitionMode: transitionMode);
            }
            catch (ConfigValidationException ex)
            {
                throw new BossPhaseDataValidationException(ex.Message, prefix, sourceName);
            }
            catch (ArgumentException ex)
            {
                throw new BossPhaseDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new BossPhaseDataValidationException(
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
