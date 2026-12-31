using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Serialization;

namespace StarGrid.Core.Relic
{
    /// <summary>
    /// 遗物 JSON 校验与加载异常（附带来源文件名与字段路径）。
    /// </summary>
    public sealed class RelicDataValidationException : Exception
    {
        public string FieldPath { get; }
        public string SourceName { get; }
        public string RawMessage { get; }

        public RelicDataValidationException(string message, string fieldPath = "$", string sourceName = null)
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
    /// 纯 C#、零外部依赖的遗物 JSON 解析与加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 复用 <see cref="SimpleJsonReader"/>，支持单文件单遗物解析、批量命名文本加载与目录加载。
    /// </summary>
    public static class RelicDatabaseJsonLoader
    {
        public const int CurrentSchemaVersion = 2;

        private const char ForbiddenTriangleChar = '\u25B6';
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>匹配未纳入【...】词条体系的裸属性+数值表述（如 攻击+3、攻击力+6、防御 +3、生命 +5%、速度 +2、减伤 +2、破防 +4、ATK +3）。</summary>
        private static readonly Regex RawStatPlusRegex = new Regex(
            @"(?:最大生命值?|生命上限|生命值?|攻击力?|防御力?|速度|暴击率?|暴伤|暴击伤害|格挡率?|破击率?|破防|固定减伤|减伤|护盾|星御|固伤|ATK|DEF|HP|SPD)\s*[+＋]\s*\d+(?:\.\d+)?\s*%?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>匹配未纳入【...】词条体系的动词+裸属性数值或裸百分比护盾表述（如 提升最大生命 20、获得 12% 最大生命的护盾）。</summary>
        private static readonly Regex RawStatVerbOrShieldRegex = new Regex(
            @"(?:(?:提升|增加|提高|获得|附加|展开)\s*(?:全队|我方|自身|前排|中排|后排|全体存活友方|全体友方|存活友方)?\s*(?:最大生命值?|生命上限|生命值?|攻击力?|防御力?|速度|固定减伤|减伤|破防|护盾|星御)\s*\d+(?:\.\d+)?\s*(?:%|点)?|\d+(?:\.\d+)?\s*%\s*最大生命(?:值)?(?:的)?\s*(?:护盾|星御))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>判断 <see cref="StatBonus"/> 是否包含任何非零裸常驻属性加成。</summary>
        public static bool HasNonZeroPassiveStatBonus(StatBonus bonus)
        {
            return bonus.AttackFlat != 0
                || bonus.DefenseFlat != 0
                || Math.Abs(bonus.SpeedPercent) > 1e-12
                || Math.Abs(bonus.MaxHpPercent) > 1e-12
                || Math.Abs(bonus.AttackPercent) > 1e-12
                || bonus.MaxHpFlat != 0
                || bonus.SpeedFlat != 0
                || bonus.DamageReductionFlat != 0
                || bonus.ArmorPierceFlat != 0;
        }

        /// <summary>剥离文本中的全部 【...】 标准词条令牌，仅保留括号外的普通正文供裸数值扫描。</summary>
        public static string StripBracketedKeywordTokens(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            int index = 0;
            while (index < text.Length)
            {
                if (text[index] == '【')
                {
                    int close = text.IndexOf('】', index + 1);
                    if (close > index)
                    {
                        sb.Append(' ');
                        index = close + 1;
                        continue;
                    }
                }

                sb.Append(text[index]);
                index++;
            }

            return sb.ToString();
        }

        /// <summary>扫描文本在 【...】 词条括号之外是否存在裸数值属性加成表述，返回全部命中片段。</summary>
        public static IReadOnlyList<string> FindRawStatBoostPhrases(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            string outsideBrackets = StripBracketedKeywordTokens(text);
            if (string.IsNullOrWhiteSpace(outsideBrackets))
            {
                return Array.Empty<string>();
            }

            var matches = new List<string>();
            MatchCollection plusMatches = RawStatPlusRegex.Matches(outsideBrackets);
            for (int i = 0; i < plusMatches.Count; i++)
            {
                string val = plusMatches[i].Value.Trim();
                if (!string.IsNullOrEmpty(val) && !matches.Contains(val))
                {
                    matches.Add(val);
                }
            }

            MatchCollection verbMatches = RawStatVerbOrShieldRegex.Matches(outsideBrackets);
            for (int i = 0; i < verbMatches.Count; i++)
            {
                string val = verbMatches[i].Value.Trim();
                if (!string.IsNullOrEmpty(val) && !matches.Contains(val))
                {
                    matches.Add(val);
                }
            }

            return matches.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(matches.ToArray());
        }

        /// <summary>校验单个遗物定义是否严格满足 T58 纯词条规范（无非零裸常驻属性、无括号外裸数值文案、无 U+25B6）。</summary>
        public static void ValidateKeywordOnlyContract(RelicDefinition relic, string sourceName = null)
        {
            if (relic == null)
            {
                throw new ArgumentNullException(nameof(relic));
            }

            RejectForbiddenChar(relic.RelicId, "relicId", sourceName);
            RejectForbiddenChar(relic.DisplayName, "displayName", sourceName);
            RejectForbiddenChar(relic.Description, "description", sourceName);
            RejectForbiddenChar(relic.EffectTag, "effectTag", sourceName);
            RejectForbiddenChar(relic.LoreText, "loreText", sourceName);
            RejectForbiddenChar(relic.SpecialMechanismTag, "specialMechanismTag", sourceName);

            RejectRawStatBoostText(relic.Description, "description", sourceName);
            RejectRawStatBoostText(relic.EffectTag, "effectTag", sourceName);

            if (HasNonZeroPassiveStatBonus(relic.PassiveStatBonus))
            {
                throw new RelicDataValidationException(
                    $"Relic '{relic.RelicId}' contains non-zero passiveStatBonus; all relic effects must use standard keyword triggerEffects[].",
                    "passiveStatBonus",
                    sourceName);
            }
        }

        private static readonly HashSet<string> KnownRelicKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "relicId",
            "displayName",
            "star",
            "rarity",
            "description",
            "effectTag",
            "loreText",
            "loreTag",
            "faction",
            "originTag",
            "eventThreadId",
            "specialMechanismTag",
            "bossOnly",
            "eventOnly",
            "easterEggOnly",
            "passiveStatBonus",
            "triggerEffects"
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

        private static readonly HashSet<string> KnownStatBonusKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "attackFlat",
            "defenseFlat",
            "speedPercent",
            "maxHpPercent",
            "attackPercent",
            "maxHpFlat",
            "speedFlat",
            "damageReductionFlat",
            "armorPierceFlat"
        };

        /// <summary>从单份遗物 JSON 文本严格解析并校验 <see cref="RelicDefinition"/>。</summary>
        public static RelicDefinition ParseRelicDefinition(string json, string sourceName = null)
        {
            return ParseRelicDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份遗物 JSON 文本解析并校验 <see cref="RelicDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断诊断告警。
        /// </summary>
        public static RelicDefinition ParseRelicDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new RelicDataValidationException("Relic JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                RelicDefinition definition = ParseRelicObject(root, "$", sourceName, warningList);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new RelicDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>非抛异常版本的单份遗物 JSON 解析器。</summary>
        public static bool TryParseRelicDefinition(
            string json,
            out RelicDefinition relic,
            out string error,
            string sourceName = null)
        {
            try
            {
                relic = ParseRelicDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (RelicDataValidationException ex)
            {
                relic = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                relic = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="RelicCatalog"/>。</summary>
        public static RelicCatalog LoadFromNamedJsonTexts(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合加载并构建 <see cref="RelicCatalog"/>，同时返回全部非阻断诊断告警。
        /// </summary>
        public static RelicCatalog LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var list = new List<RelicDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allWarnings = new List<string>();

            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                RelicDefinition relic = ParseRelicDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> itemWarnings,
                    entry.Key);

                if (!seenIds.Add(relic.RelicId))
                {
                    throw new RelicDataValidationException(
                        $"Duplicate relicId '{relic.RelicId}' detected in relic catalog.",
                        "relicId",
                        entry.Key);
                }

                list.Add(relic);
                for (int i = 0; i < itemWarnings.Count; i++)
                {
                    allWarnings.Add(itemWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new RelicCatalog(list);
        }

        /// <summary>从本地目录读取全部遗物 JSON 文件并构建 <see cref="RelicCatalog"/>（按路径 Ordinal 排序）。</summary>
        public static RelicCatalog LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive);
        }

        /// <summary>从本地目录读取全部遗物 JSON 文件并构建 <see cref="RelicCatalog"/>，同时输出诊断告警。</summary>
        public static RelicCatalog LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new RelicDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new RelicDataValidationException($"Relic directory not found: '{directoryPath}'.", "directoryPath");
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

        private static RelicDefinition ParseRelicObject(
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
                throw new RelicDataValidationException(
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
                    $"Relic schemaVersion {schemaVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            string relicIdPath = SimpleJsonReader.JoinPath(prefix, "relicId");
            string relicId = SimpleJsonReader.RequireString(root, "relicId", relicIdPath, sourceName).Trim();
            RejectForbiddenChar(relicId, relicIdPath, sourceName);

            string displayNamePath = SimpleJsonReader.JoinPath(prefix, "displayName");
            string displayName = SimpleJsonReader.RequireString(root, "displayName", displayNamePath, sourceName).Trim();
            RejectForbiddenChar(displayName, displayNamePath, sourceName);

            RarityTier rarity = ResolveStarAndRarity(
                root,
                RarityTier.TwoStar,
                prefix,
                sourceName);

            string descriptionPath = SimpleJsonReader.JoinPath(prefix, "description");
            string description = SimpleJsonReader.RequireString(root, "description", descriptionPath, sourceName).Trim();
            RejectForbiddenChar(description, descriptionPath, sourceName);

            string effectTagPath = SimpleJsonReader.JoinPath(prefix, "effectTag");
            string effectTag = SimpleJsonReader.RequireString(root, "effectTag", effectTagPath, sourceName).Trim();
            RejectForbiddenChar(effectTag, effectTagPath, sourceName);

            string loreTextPath = SimpleJsonReader.JoinPath(prefix, "loreText");
            string loreText = SimpleJsonReader.OptionalString(root, "loreText", string.Empty, loreTextPath, sourceName);
            RejectForbiddenChar(loreText, loreTextPath, sourceName);

            string loreTagPath = SimpleJsonReader.JoinPath(prefix, "loreTag");
            string loreTag = SimpleJsonReader.OptionalString(root, "loreTag", null, loreTagPath, sourceName);
            RejectForbiddenChar(loreTag, loreTagPath, sourceName);

            string factionPath = SimpleJsonReader.JoinPath(prefix, "faction");
            string faction = SimpleJsonReader.OptionalString(root, "faction", null, factionPath, sourceName);
            RejectForbiddenChar(faction, factionPath, sourceName);

            string originTagPath = SimpleJsonReader.JoinPath(prefix, "originTag");
            string originTag = SimpleJsonReader.OptionalString(root, "originTag", null, originTagPath, sourceName);
            RejectForbiddenChar(originTag, originTagPath, sourceName);

            string eventThreadIdPath = SimpleJsonReader.JoinPath(prefix, "eventThreadId");
            string eventThreadId = SimpleJsonReader.OptionalString(root, "eventThreadId", null, eventThreadIdPath, sourceName);
            RejectForbiddenChar(eventThreadId, eventThreadIdPath, sourceName);

            string specialMechanismTagPath = SimpleJsonReader.JoinPath(prefix, "specialMechanismTag");
            string specialMechanismTag = SimpleJsonReader.OptionalString(root, "specialMechanismTag", null, specialMechanismTagPath, sourceName);
            RejectForbiddenChar(specialMechanismTag, specialMechanismTagPath, sourceName);

            string bossOnlyPath = SimpleJsonReader.JoinPath(prefix, "bossOnly");
            bool bossOnly = SimpleJsonReader.OptionalBool(root, "bossOnly", false, bossOnlyPath, sourceName);

            string eventOnlyPath = SimpleJsonReader.JoinPath(prefix, "eventOnly");
            bool eventOnly = SimpleJsonReader.OptionalBool(root, "eventOnly", false, eventOnlyPath, sourceName);

            string easterEggOnlyPath = SimpleJsonReader.JoinPath(prefix, "easterEggOnly");
            bool easterEggOnly = SimpleJsonReader.OptionalBool(root, "easterEggOnly", false, easterEggOnlyPath, sourceName);

            string bonusPath = SimpleJsonReader.JoinPath(prefix, "passiveStatBonus");
            Dictionary<string, object> bonusObj = SimpleJsonReader.OptionalObject(root, "passiveStatBonus", bonusPath, sourceName);
            StatBonus passiveStatBonus = ParseStatBonus(bonusObj, bonusPath, sourceName, relicId, warnings);

            // T58 硬性校验（schemaVersion >= 2）：严禁在【...】词条外出现裸数值属性加成表述或非零 passiveStatBonus
            if (schemaVersion >= CurrentSchemaVersion)
            {
                RejectRawStatBoostText(description, descriptionPath, sourceName);
                RejectRawStatBoostText(effectTag, effectTagPath, sourceName);

                if (HasNonZeroPassiveStatBonus(passiveStatBonus))
                {
                    throw new RelicDataValidationException(
                        $"Relic '{relicId}' (schemaVersion {schemaVersion}) forbids non-zero passiveStatBonus; migrate all effects to standard keyword triggerEffects[].",
                        bonusPath,
                        sourceName);
                }
            }

            string triggerEffectsPath = SimpleJsonReader.JoinPath(prefix, "triggerEffects");
            List<object> triggerEffectsArray = SimpleJsonReader.OptionalArray(root, "triggerEffects", triggerEffectsPath, sourceName);
            IReadOnlyList<RelicEffectEntry> triggerEffects = ParseTriggerEffects(
                triggerEffectsArray,
                triggerEffectsPath,
                sourceName,
                relicId,
                warnings);

            foreach (KeyValuePair<string, object> kv in root)
            {
                if (!KnownRelicKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' on relic '{relicId}'; ignored for forward compatibility.");
                }
            }

            try
            {
                return new RelicDefinition(
                    relicId: relicId,
                    displayName: displayName,
                    description: description,
                    effectTag: effectTag,
                    rarity: rarity,
                    passiveStatBonus: passiveStatBonus,
                    triggerEffects: triggerEffects,
                    loreText: loreText,
                    loreTag: loreTag,
                    faction: faction,
                    originTag: originTag,
                    eventThreadId: eventThreadId,
                    specialMechanismTag: specialMechanismTag,
                    bossOnly: bossOnly,
                    eventOnly: eventOnly,
                    easterEggOnly: easterEggOnly);
            }
            catch (ArgumentException ex)
            {
                throw new RelicDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static IReadOnlyList<RelicEffectEntry> ParseTriggerEffects(
            List<object> rawArray,
            string prefix,
            string sourceName,
            string relicId,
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
                    throw new RelicDataValidationException(
                        $"Duplicate triggerEffect effectId '{effectId}' on relic '{relicId}'.",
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
                CombatTriggerTiming trigger = CombatTriggerTimingHelper.ParseOrCustom(rawTrigger, out string triggerWarning);
                if (!string.IsNullOrEmpty(triggerWarning))
                {
                    AddWarning(warnings, sourceName, triggerPath, $"Relic '{relicId}' effect '{effectId}': {triggerWarning}");
                }

                string targetScopePath = SimpleJsonReader.JoinPath(itemPath, "targetScope");
                string rawTargetScope = SimpleJsonReader.OptionalString(obj, "targetScope", null, targetScopePath, sourceName);
                CombatTargetSelector targetScope = CombatTargetSelectorHelper.ParseOrCustom(rawTargetScope, out string targetWarning);
                if (!string.IsNullOrEmpty(targetWarning))
                {
                    AddWarning(warnings, sourceName, targetScopePath, $"Relic '{relicId}' effect '{effectId}': {targetWarning}");
                }

                string effectTypePath = SimpleJsonReader.JoinPath(itemPath, "effectType");
                string rawEffectType = SimpleJsonReader.OptionalString(obj, "effectType", null, effectTypePath, sourceName);
                RelicEffectType effectType = RelicEffectTypeHelper.ParseOrCustom(rawEffectType, out string effectTypeWarning);
                if (!string.IsNullOrEmpty(effectTypeWarning))
                {
                    AddWarning(warnings, sourceName, effectTypePath, $"Relic '{relicId}' effect '{effectId}': {effectTypeWarning}");
                }

                string keywordTokenPath = SimpleJsonReader.JoinPath(itemPath, "keywordToken");
                string keywordToken = SimpleJsonReader.OptionalString(obj, "keywordToken", string.Empty, keywordTokenPath, sourceName);
                RejectForbiddenChar(keywordToken, keywordTokenPath, sourceName);

                string valuePath = SimpleJsonReader.JoinPath(itemPath, "value");
                double? value = SimpleJsonReader.OptionalNullableDouble(obj, "value", valuePath, sourceName);
                if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
                {
                    throw new RelicDataValidationException(
                        $"Property 'value' on triggerEffect '{effectId}' must be a finite number.",
                        valuePath,
                        sourceName);
                }

                string durationPath = SimpleJsonReader.JoinPath(itemPath, "duration");
                int? duration = SimpleJsonReader.OptionalNullableInt(obj, "duration", durationPath, sourceName);
                if (duration.HasValue && duration.Value < 0)
                {
                    throw new RelicDataValidationException(
                        $"Property 'duration' on triggerEffect '{effectId}' must be >= 0, got {duration.Value}.",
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
                        RejectForbiddenChar(stringified, paramPath, sourceName);
                        extraParams[kv.Key] = stringified;
                    }
                }

                string roundMinPath = SimpleJsonReader.JoinPath(itemPath, "roundMin");
                int? roundMin = SimpleJsonReader.OptionalNullableInt(obj, "roundMin", roundMinPath, sourceName);
                if (roundMin.HasValue && roundMin.Value < 1)
                {
                    throw new RelicDataValidationException(
                        $"Property 'roundMin' on triggerEffect '{effectId}' must be >= 1, got {roundMin.Value}.",
                        roundMinPath,
                        sourceName);
                }

                string roundMaxPath = SimpleJsonReader.JoinPath(itemPath, "roundMax");
                int? roundMax = SimpleJsonReader.OptionalNullableInt(obj, "roundMax", roundMaxPath, sourceName);
                if (roundMax.HasValue && roundMax.Value < 1)
                {
                    throw new RelicDataValidationException(
                        $"Property 'roundMax' on triggerEffect '{effectId}' must be >= 1, got {roundMax.Value}.",
                        roundMaxPath,
                        sourceName);
                }

                if (roundMin.HasValue && roundMax.HasValue && roundMin.Value > roundMax.Value)
                {
                    throw new RelicDataValidationException(
                        $"Property 'roundMin' ({roundMin.Value}) cannot exceed 'roundMax' ({roundMax.Value}) on triggerEffect '{effectId}'.",
                        roundMinPath,
                        sourceName);
                }

                string roundEqualsPath = SimpleJsonReader.JoinPath(itemPath, "roundEquals");
                int? roundEquals = SimpleJsonReader.OptionalNullableInt(obj, "roundEquals", roundEqualsPath, sourceName);
                if (roundEquals.HasValue && roundEquals.Value < 1)
                {
                    throw new RelicDataValidationException(
                        $"Property 'roundEquals' on triggerEffect '{effectId}' must be >= 1, got {roundEquals.Value}.",
                        roundEqualsPath,
                        sourceName);
                }

                string maxTriggersPerRoundPath = SimpleJsonReader.JoinPath(itemPath, "maxTriggersPerRound");
                int? maxTriggersPerRound = SimpleJsonReader.OptionalNullableInt(obj, "maxTriggersPerRound", maxTriggersPerRoundPath, sourceName);
                if (maxTriggersPerRound.HasValue && maxTriggersPerRound.Value < 0)
                {
                    throw new RelicDataValidationException(
                        $"Property 'maxTriggersPerRound' on triggerEffect '{effectId}' must be >= 0, got {maxTriggersPerRound.Value}.",
                        maxTriggersPerRoundPath,
                        sourceName);
                }

                string maxTriggersPerBattlePath = SimpleJsonReader.JoinPath(itemPath, "maxTriggersPerBattle");
                int? maxTriggersPerBattle = SimpleJsonReader.OptionalNullableInt(obj, "maxTriggersPerBattle", maxTriggersPerBattlePath, sourceName);
                if (maxTriggersPerBattle.HasValue && maxTriggersPerBattle.Value < 0)
                {
                    throw new RelicDataValidationException(
                        $"Property 'maxTriggersPerBattle' on triggerEffect '{effectId}' must be >= 0, got {maxTriggersPerBattle.Value}.",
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
                            $"Unknown extension property '{kv.Key}' on triggerEffect '{effectId}' of relic '{relicId}'; ignored for forward compatibility.");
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
                    throw new RelicDataValidationException(ex.Message, itemPath, sourceName);
                }
            }

            return Array.AsReadOnly(entries.ToArray());
        }

        private static StatBonus ParseStatBonus(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName,
            string relicId,
            List<string> warnings)
        {
            if (obj == null)
            {
                return default;
            }

            int attackFlat = SimpleJsonReader.OptionalInt(obj, "attackFlat", 0, SimpleJsonReader.JoinPath(prefix, "attackFlat"), sourceName);
            int defenseFlat = SimpleJsonReader.OptionalInt(obj, "defenseFlat", 0, SimpleJsonReader.JoinPath(prefix, "defenseFlat"), sourceName);
            double speedPercent = SimpleJsonReader.OptionalDouble(obj, "speedPercent", 0.0, SimpleJsonReader.JoinPath(prefix, "speedPercent"), sourceName);
            double maxHpPercent = SimpleJsonReader.OptionalDouble(obj, "maxHpPercent", 0.0, SimpleJsonReader.JoinPath(prefix, "maxHpPercent"), sourceName);
            double attackPercent = SimpleJsonReader.OptionalDouble(obj, "attackPercent", 0.0, SimpleJsonReader.JoinPath(prefix, "attackPercent"), sourceName);
            int maxHpFlat = SimpleJsonReader.OptionalInt(obj, "maxHpFlat", 0, SimpleJsonReader.JoinPath(prefix, "maxHpFlat"), sourceName);
            int speedFlat = SimpleJsonReader.OptionalInt(obj, "speedFlat", 0, SimpleJsonReader.JoinPath(prefix, "speedFlat"), sourceName);
            int damageReductionFlat = SimpleJsonReader.OptionalInt(obj, "damageReductionFlat", 0, SimpleJsonReader.JoinPath(prefix, "damageReductionFlat"), sourceName);
            int armorPierceFlat = SimpleJsonReader.OptionalInt(obj, "armorPierceFlat", 0, SimpleJsonReader.JoinPath(prefix, "armorPierceFlat"), sourceName);

            foreach (KeyValuePair<string, object> kv in obj)
            {
                if (!KnownStatBonusKeys.Contains(kv.Key))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        SimpleJsonReader.JoinPath(prefix, kv.Key),
                        $"Unknown extension property '{kv.Key}' in passiveStatBonus on relic '{relicId}'; ignored for forward compatibility.");
                }
            }

            return new StatBonus(
                attackFlat: attackFlat,
                defenseFlat: defenseFlat,
                speedPercent: speedPercent,
                maxHpPercent: maxHpPercent,
                attackPercent: attackPercent,
                maxHpFlat: maxHpFlat,
                speedFlat: speedFlat,
                damageReductionFlat: damageReductionFlat,
                armorPierceFlat: armorPierceFlat);
        }

        private static RarityTier ResolveStarAndRarity(
            Dictionary<string, object> obj,
            RarityTier defaultValue,
            string prefix,
            string sourceName)
        {
            string starPath = SimpleJsonReader.JoinPath(prefix, "star");
            string rarityPath = SimpleJsonReader.JoinPath(prefix, "rarity");

            int? parsedStar = OptionalStar(obj, "star", starPath, sourceName);
            RarityTier? parsedRarity = OptionalNullableRarity(obj, "rarity", rarityPath, sourceName);

            if (parsedStar.HasValue && parsedRarity.HasValue && (int)parsedRarity.Value != parsedStar.Value)
            {
                throw new RelicDataValidationException(
                    $"Conflicting relic tier fields: 'star' ({parsedStar.Value}) does not match 'rarity' ({parsedRarity.Value} = {(int)parsedRarity.Value}).",
                    starPath,
                    sourceName);
            }

            if (parsedStar.HasValue)
            {
                return (RarityTier)parsedStar.Value;
            }

            return parsedRarity ?? defaultValue;
        }

        private static int? OptionalStar(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is JsonNumber num && num.IsInteger
                && int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal))
            {
                var cast = (RarityTier)intVal;
                if (Enum.IsDefined(typeof(RarityTier), cast))
                {
                    return intVal;
                }
            }

            throw new RelicDataValidationException(
                $"Property '{key}' must be an integer 1, 2, or 3.",
                path,
                sourceName);
        }

        private static RarityTier? OptionalNullableRarity(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                if (Enum.TryParse(text.Trim(), ignoreCase: true, out RarityTier parsed)
                    && Enum.IsDefined(typeof(RarityTier), parsed))
                {
                    return parsed;
                }

                throw new RelicDataValidationException($"Invalid RarityTier value '{text}'.", path, sourceName);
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

            throw new RelicDataValidationException(
                $"Property '{key}' must be a valid RarityTier string (OneStar/TwoStar/ThreeStar) or integer (1/2/3).",
                path,
                sourceName);
        }

        private static void RejectForbiddenChar(string value, string path, string sourceName)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new RelicDataValidationException(
                    "Text contains forbidden character U+25B6 (replace with ASCII '>' or remove).",
                    path,
                    sourceName);
            }
        }

        private static void RejectRawStatBoostText(string value, string path, string sourceName)
        {
            IReadOnlyList<string> rawPhrases = FindRawStatBoostPhrases(value);
            if (rawPhrases.Count > 0)
            {
                throw new RelicDataValidationException(
                    $"Text contains raw stat boost phrase(s) outside 【...】 keyword tokens: {string.Join(", ", rawPhrases)}. Use standard 【词条名-数值】 tokens instead.",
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
