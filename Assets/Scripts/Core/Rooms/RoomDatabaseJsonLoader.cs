using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using StarGrid.Core.Combat;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 房间数据库加载结果快照（包含已构建的只读数据库与防御性解析产出的非阻断告警列表）。
    /// </summary>
    public sealed class RoomLoadResult
    {
        public RoomDatabase Database { get; }
        public IReadOnlyList<string> Warnings { get; }
        public bool HasWarnings => Warnings.Count > 0;

        public RoomLoadResult(RoomDatabase database, IReadOnlyList<string> warnings)
        {
            Database = database ?? throw new ArgumentNullException(nameof(database));
            Warnings = warnings ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// 纯 C#、零外部依赖的房间 JSON 解析器与数据库加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 支持 Battle / Elite / Boss / Event / Reward 五类房间的严格 schema 校验、对话树校验、战斗房间规则防御性解析与目录/批量文本加载。
    /// </summary>
    public static class RoomDatabaseJsonLoader
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HashSet<string> KnownCombatRuleKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "ruleId",
            "displayName",
            "description",
            "trigger",
            "targetScope",
            "effectKind",
            "value",
            "element",
            "keywords",
            "isEnabled",
            "extraParams"
        };

        /// <summary>从单份房间 JSON 文本严格解析并校验 <see cref="RoomDefinition"/>。</summary>
        public static RoomDefinition ParseRoomDefinition(string json, string sourceName = null)
        {
            return ParseRoomDefinitionWithDiagnostics(json, out _, sourceName);
        }

        /// <summary>
        /// 从单份房间 JSON 文本解析并校验 <see cref="RoomDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断防御性告警。
        /// </summary>
        public static RoomDefinition ParseRoomDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new RoomDataValidationException("Room JSON cannot be null or whitespace.", "$", sourceName);
            }

            var warningList = new List<string>();
            var parser = new JsonParser(json, sourceName);
            object rootObj = parser.ParseRoot();
            Dictionary<string, object> root = RequireObject(rootObj, "$", sourceName);
            RoomDefinition definition = ParseRoomObject(root, "$", sourceName, warningList);
            warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
            return definition;
        }

        /// <summary>非抛异常版本的单份房间 JSON 解析器。</summary>
        public static bool TryParseRoomDefinition(
            string json,
            out RoomDefinition room,
            out string error,
            string sourceName = null)
        {
            try
            {
                room = ParseRoomDefinition(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (RoomDataValidationException ex)
            {
                room = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                room = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从多份匿名 JSON 文本构建内存 <see cref="RoomDatabase"/>。</summary>
        public static RoomDatabase LoadFromJsonTexts(IEnumerable<string> jsonTexts)
        {
            if (jsonTexts == null)
            {
                throw new ArgumentNullException(nameof(jsonTexts));
            }

            var rooms = new List<RoomDefinition>();
            int index = 0;
            foreach (string json in jsonTexts)
            {
                rooms.Add(ParseRoomDefinition(json, $"json[{index}]"));
                index++;
            }

            return new RoomDatabase(rooms);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合构建内存 <see cref="RoomDatabase"/>，报错时精确指向文件名。
        /// </summary>
        public static RoomDatabase LoadFromNamedJsonTexts(IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            return LoadFromNamedJsonTextsWithDiagnostics(namedJsonTexts, out _);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合构建内存 <see cref="RoomDatabase"/>，并返回全部非阻断防御性诊断告警。
        /// </summary>
        public static RoomDatabase LoadFromNamedJsonTextsWithDiagnostics(
            IEnumerable<KeyValuePair<string, string>> namedJsonTexts,
            out IReadOnlyList<string> warnings)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var rooms = new List<RoomDefinition>();
            var allWarnings = new List<string>();
            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                RoomDefinition room = ParseRoomDefinitionWithDiagnostics(entry.Value, out IReadOnlyList<string> roomWarnings, entry.Key);
                rooms.Add(room);
                for (int i = 0; i < roomWarnings.Count; i++)
                {
                    allWarnings.Add(roomWarnings[i]);
                }
            }

            warnings = allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray());
            return new RoomDatabase(rooms);
        }

        /// <summary>
        /// 从本地目录读取全部房间 JSON 文件并构建 <see cref="RoomDatabase"/>（默认递归子目录并按路径 Ordinal 排序）。
        /// </summary>
        public static RoomDatabase LoadFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = true)
        {
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive).Database;
        }

        /// <summary>
        /// 从本地目录读取全部房间 JSON 文件并返回 <see cref="RoomLoadResult"/>（含数据库与全部防御性解析告警）。
        /// </summary>
        public static RoomLoadResult LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = true)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new RoomDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new RoomDataValidationException($"Room directory not found: '{directoryPath}'.", "directoryPath");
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

            RoomDatabase db = LoadFromNamedJsonTextsWithDiagnostics(namedTexts, out warnings);
            return new RoomLoadResult(db, warnings);
        }

        // ==================================================================
        // 对象映射与严格字段校验
        // ==================================================================

        private static RoomDefinition ParseRoomObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            int schemaVersion = OptionalInt(
                root,
                "schemaVersion",
                RoomDefinition.CurrentSchemaVersion,
                JoinPath(prefix, "schemaVersion"),
                sourceName);

            string roomId = RequireString(root, "roomId", JoinPath(prefix, "roomId"), sourceName);
            string displayName = RequireString(root, "displayName", JoinPath(prefix, "displayName"), sourceName);
            MapNodeType nodeType = RequireEnum<MapNodeType>(root, "nodeType", JoinPath(prefix, "nodeType"), sourceName);
            int layerMin = OptionalInt(root, "layerMin", 1, JoinPath(prefix, "layerMin"), sourceName);
            int layerMax = OptionalInt(root, "layerMax", layerMin, JoinPath(prefix, "layerMax"), sourceName);
            int weight = OptionalInt(root, "weight", 100, JoinPath(prefix, "weight"), sourceName);

            if (layerMin < 1)
            {
                throw new RoomDataValidationException(
                    $"Property 'layerMin' must be >= 1, got {layerMin}.",
                    JoinPath(prefix, "layerMin"),
                    sourceName);
            }

            if (layerMin > layerMax)
            {
                throw new RoomDataValidationException(
                    $"Property 'layerMin' ({layerMin}) cannot be greater than 'layerMax' ({layerMax}).",
                    JoinPath(prefix, "layerMax"),
                    sourceName);
            }

            if (weight < 0)
            {
                throw new RoomDataValidationException(
                    $"Property 'weight' must be >= 0, got {weight}.",
                    JoinPath(prefix, "weight"),
                    sourceName);
            }

            string bgmKey = OptionalNullableString(root, "bgmKey", JoinPath(prefix, "bgmKey"), sourceName);
            string introDialogue = OptionalNullableString(root, "introDialogue", JoinPath(prefix, "introDialogue"), sourceName);
            IReadOnlyList<string> tags = ParseOptionalStringArray(root, "tags", JoinPath(prefix, "tags"), sourceName);

            CombatRoomPayload combatPayload = null;
            EventRoomPayload eventPayload = null;
            RewardRoomPayload rewardPayload = null;

            switch (nodeType)
            {
                case MapNodeType.Battle:
                case MapNodeType.Elite:
                case MapNodeType.Boss:
                    Dictionary<string, object> combatObj = RequireObjectProperty(
                        root,
                        "combat",
                        JoinPath(prefix, "combat"),
                        sourceName);
                    combatPayload = ParseCombatPayload(combatObj, nodeType, JoinPath(prefix, "combat"), sourceName, warnings);
                    break;

                case MapNodeType.Event:
                    Dictionary<string, object> eventObj = RequireObjectProperty(
                        root,
                        "event",
                        JoinPath(prefix, "event"),
                        sourceName);
                    eventPayload = ParseEventPayload(eventObj, JoinPath(prefix, "event"), sourceName);
                    break;

                case MapNodeType.Reward:
                    Dictionary<string, object> rewardObj = RequireObjectProperty(
                        root,
                        "reward",
                        JoinPath(prefix, "reward"),
                        sourceName);
                    rewardPayload = ParseRewardPayload(rewardObj, JoinPath(prefix, "reward"), sourceName);
                    break;

                default:
                    throw new RoomDataValidationException(
                        $"Unsupported room nodeType '{nodeType}' in current room schema.",
                        JoinPath(prefix, "nodeType"),
                        sourceName);
            }

            try
            {
                return new RoomDefinition(
                    roomId: roomId,
                    displayName: displayName,
                    nodeType: nodeType,
                    layerMin: layerMin,
                    layerMax: layerMax,
                    weight: weight,
                    bgmKey: bgmKey,
                    introDialogue: introDialogue,
                    tags: tags,
                    combatPayload: combatPayload,
                    eventPayload: eventPayload,
                    rewardPayload: rewardPayload,
                    schemaVersion: schemaVersion);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.Message, ex.FieldPath, sourceName);
            }
        }

        private static CombatRoomPayload ParseCombatPayload(
            Dictionary<string, object> obj,
            MapNodeType defaultRewardTier,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            string slotsPath = JoinPath(prefix, "enemySlots");
            List<object> rawSlots = RequireArrayProperty(obj, "enemySlots", slotsPath, sourceName);
            if (rawSlots.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Combat room 'enemySlots' cannot be empty.",
                    slotsPath,
                    sourceName);
            }

            var slots = new CombatEnemySlot[rawSlots.Count];
            var seenIndices = new HashSet<int>();
            for (int i = 0; i < rawSlots.Count; i++)
            {
                string itemPath = $"{slotsPath}[{i}]";
                Dictionary<string, object> slotObj = RequireObject(rawSlots[i], itemPath, sourceName);
                int slotIndex = RequireInt(slotObj, "slotIndex", JoinPath(itemPath, "slotIndex"), sourceName);
                string enemyUnitId = RequireString(slotObj, "enemyUnitId", JoinPath(itemPath, "enemyUnitId"), sourceName);

                if (slotIndex < CombatEnemySlot.MinSlotIndex || slotIndex > CombatEnemySlot.MaxSlotIndex)
                {
                    throw new RoomDataValidationException(
                        $"Combat enemy slotIndex must be within [{CombatEnemySlot.MinSlotIndex}..{CombatEnemySlot.MaxSlotIndex}], got {slotIndex}.",
                        JoinPath(itemPath, "slotIndex"),
                        sourceName);
                }

                if (!seenIndices.Add(slotIndex))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate combat enemy slotIndex {slotIndex}.",
                        JoinPath(itemPath, "slotIndex"),
                        sourceName);
                }

                slots[i] = new CombatEnemySlot(slotIndex, enemyUnitId);
            }

            MapNodeType rewardTier = OptionalEnum(
                obj,
                "rewardTier",
                defaultRewardTier,
                JoinPath(prefix, "rewardTier"),
                sourceName);

            string bossPhaseProfileId = OptionalNullableString(
                obj,
                "bossPhaseProfileId",
                JoinPath(prefix, "bossPhaseProfileId"),
                sourceName);

            IReadOnlyList<CombatRoomRuleDefinition> rules = ParseOptionalCombatRules(
                obj,
                "rules",
                JoinPath(prefix, "rules"),
                sourceName,
                warnings);

            return new CombatRoomPayload(slots, rewardTier, bossPhaseProfileId, rules);
        }

        private static IReadOnlyList<CombatRoomRuleDefinition> ParseOptionalCombatRules(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName,
            List<string> warnings)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<CombatRoomRuleDefinition>();
            }

            if (!(raw is List<object> array))
            {
                throw new RoomDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<CombatRoomRuleDefinition>();
            }

            var rules = new CombatRoomRuleDefinition[array.Count];
            var seenRuleIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> ruleObj = RequireObject(array[i], itemPath, sourceName);

                string ruleId = RequireString(ruleObj, "ruleId", JoinPath(itemPath, "ruleId"), sourceName).Trim();
                if (!seenRuleIds.Add(ruleId))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate combat room ruleId '{ruleId}'.",
                        JoinPath(itemPath, "ruleId"),
                        sourceName);
                }

                string displayName = RequireString(ruleObj, "displayName", JoinPath(itemPath, "displayName"), sourceName);
                string description = OptionalNullableString(ruleObj, "description", JoinPath(itemPath, "description"), sourceName);
                string rawTrigger = OptionalNullableString(ruleObj, "trigger", JoinPath(itemPath, "trigger"), sourceName);
                CombatTriggerTiming trigger = CombatTriggerTimingHelper.ParseOrCustom(rawTrigger, out string triggerWarning);
                if (!string.IsNullOrEmpty(triggerWarning))
                {
                    AddWarning(warnings, sourceName, JoinPath(itemPath, "trigger"), triggerWarning);
                }

                string targetScope = OptionalNullableString(ruleObj, "targetScope", JoinPath(itemPath, "targetScope"), sourceName);
                string rawEffectKind = OptionalNullableString(ruleObj, "effectKind", JoinPath(itemPath, "effectKind"), sourceName);
                RoomRuleEffectKind effectKind = ParseRoomRuleEffectKindOrCustom(
                    rawEffectKind,
                    sourceName,
                    JoinPath(itemPath, "effectKind"),
                    warnings);

                double? value = OptionalNullableDouble(ruleObj, "value", JoinPath(itemPath, "value"), sourceName);
                ElementType element = ParseOptionalRuleElement(
                    ruleObj,
                    "element",
                    JoinPath(itemPath, "element"),
                    sourceName,
                    warnings);

                IReadOnlyList<string> keywords = ParseOptionalRuleKeywords(
                    ruleObj,
                    "keywords",
                    JoinPath(itemPath, "keywords"),
                    sourceName,
                    ruleId,
                    warnings);

                bool isEnabled = OptionalBool(ruleObj, "isEnabled", true, JoinPath(itemPath, "isEnabled"), sourceName);
                Dictionary<string, string> extraParams = ParseRuleExtraParams(
                    ruleObj,
                    itemPath,
                    sourceName,
                    ruleId,
                    warnings);

                rules[i] = new CombatRoomRuleDefinition(
                    ruleId: ruleId,
                    displayName: displayName,
                    trigger: trigger,
                    effectKind: effectKind,
                    description: description,
                    rawTrigger: rawTrigger,
                    targetScope: targetScope,
                    rawEffectKind: rawEffectKind,
                    value: value,
                    element: element,
                    keywords: keywords,
                    isEnabled: isEnabled,
                    extraParams: extraParams);
            }

            return Array.AsReadOnly(rules);
        }

        private static RoomRuleEffectKind ParseRoomRuleEffectKindOrCustom(
            string rawEffectKind,
            string sourceName,
            string path,
            List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(rawEffectKind))
            {
                AddWarning(warnings, sourceName, path, "Combat rule effectKind is null or empty; mapped to RoomRuleEffectKind.None.");
                return RoomRuleEffectKind.None;
            }

            string trimmed = rawEffectKind.Trim();
            if (!IsNumericToken(trimmed)
                && Enum.TryParse(trimmed, ignoreCase: true, out RoomRuleEffectKind parsed)
                && Enum.IsDefined(typeof(RoomRuleEffectKind), parsed))
            {
                return parsed;
            }

            AddWarning(
                warnings,
                sourceName,
                path,
                $"Unknown RoomRuleEffectKind '{trimmed}'; mapped to RoomRuleEffectKind.Custom (rawEffectKind preserved).");
            return RoomRuleEffectKind.Custom;
        }

        private static ElementType ParseOptionalRuleElement(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName,
            List<string> warnings)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return ElementType.None;
            }

            if (!(raw is string text))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a string or null.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return ElementType.None;
            }

            string trimmed = text.Trim();
            if (!IsNumericToken(trimmed)
                && Enum.TryParse(trimmed, ignoreCase: true, out ElementType parsed)
                && ElementTypeUtility.IsDefined(parsed))
            {
                return parsed;
            }

            if (ElementTypeUtility.TryParseChinese(trimmed, out ElementType chineseParsed))
            {
                return chineseParsed;
            }

            AddWarning(
                warnings,
                sourceName,
                path,
                $"Unknown ElementType '{trimmed}' in combat rule; falling back to ElementType.None.");
            return ElementType.None;
        }

        private static IReadOnlyList<string> ParseOptionalRuleKeywords(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName,
            string ruleId,
            List<string> warnings)
        {
            IReadOnlyList<string> keywords = ParseOptionalStringArray(parent, propertyName, prefix, sourceName);
            for (int i = 0; i < keywords.Count; i++)
            {
                string kw = keywords[i];
                if (!KeywordCatalog.Default.TryGetByDisplayName(kw, out _)
                    && !KeywordCatalog.Default.TryGetById(kw, out _))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        $"{prefix}[{i}]",
                        $"Unknown keyword '{kw}' in combat rule '{ruleId}'; preserved for forward compatibility.");
                }
            }

            return keywords;
        }

        private static Dictionary<string, string> ParseRuleExtraParams(
            Dictionary<string, object> ruleObj,
            string itemPath,
            string sourceName,
            string ruleId,
            List<string> warnings)
        {
            var extra = new Dictionary<string, string>(StringComparer.Ordinal);

            if (ruleObj.TryGetValue("extraParams", out object rawExtra) && rawExtra != null)
            {
                string extraPath = JoinPath(itemPath, "extraParams");
                Dictionary<string, object> extraObj = RequireObject(rawExtra, extraPath, sourceName);
                foreach (KeyValuePair<string, object> kv in extraObj)
                {
                    string key = kv.Key.Trim();
                    string stringified = StringifyJsonValue(kv.Value);
                    extra[key] = stringified;
                    AddWarning(
                        warnings,
                        sourceName,
                        JoinPath(extraPath, key),
                        $"Unrecognized extraParams key '{key}'='{stringified}' in combat rule '{ruleId}'; preserved for forward compatibility.");
                }
            }

            foreach (KeyValuePair<string, object> kv in ruleObj)
            {
                if (KnownCombatRuleKeys.Contains(kv.Key))
                {
                    continue;
                }

                string key = kv.Key.Trim();
                string stringified = StringifyJsonValue(kv.Value);
                if (!extra.ContainsKey(key))
                {
                    extra[key] = stringified;
                }

                AddWarning(
                    warnings,
                    sourceName,
                    JoinPath(itemPath, key),
                    $"Unknown extension property '{key}'='{stringified}' on combat rule '{ruleId}'; captured into extraParams.");
            }

            return extra;
        }

        private static string StringifyJsonValue(object value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            if (value is string s)
            {
                return s;
            }

            if (value is bool b)
            {
                return b ? "true" : "false";
            }

            if (value is JsonNumber num)
            {
                return num.Raw;
            }

            if (value is List<object> list)
            {
                var sb = new StringBuilder();
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(',');
                    }

                    sb.Append(StringifyJsonValue(list[i]));
                }

                sb.Append(']');
                return sb.ToString();
            }

            if (value is Dictionary<string, object> dict)
            {
                var sb = new StringBuilder();
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }

                    first = false;
                    sb.Append(kv.Key).Append(':').Append(StringifyJsonValue(kv.Value));
                }

                sb.Append('}');
                return sb.ToString();
            }

            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static EventRoomPayload ParseEventPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName)
        {
            DialogueTreeDefinition dialogueTree = ParseOptionalDialogueTree(
                obj,
                "dialogueTree",
                JoinPath(prefix, "dialogueTree"),
                sourceName);

            string bodyText = dialogueTree != null
                ? OptionalNullableString(obj, "bodyText", JoinPath(prefix, "bodyText"), sourceName)
                : RequireString(obj, "bodyText", JoinPath(prefix, "bodyText"), sourceName);

            string choicesPath = JoinPath(prefix, "choices");
            List<object> rawChoices;
            if (dialogueTree != null)
            {
                if (!obj.TryGetValue("choices", out object rawChoicesObj) || rawChoicesObj == null)
                {
                    rawChoices = null;
                }
                else if (rawChoicesObj is List<object> list)
                {
                    rawChoices = list;
                }
                else
                {
                    throw new RoomDataValidationException("Property 'choices' must be a JSON array.", choicesPath, sourceName);
                }
            }
            else
            {
                rawChoices = RequireArrayProperty(obj, "choices", choicesPath, sourceName);
                if (rawChoices.Count == 0)
                {
                    throw new RoomDataValidationException(
                        "Event room 'choices' cannot be empty.",
                        choicesPath,
                        sourceName);
                }
            }

            EventChoiceDefinition[] choices = Array.Empty<EventChoiceDefinition>();
            if (rawChoices != null && rawChoices.Count > 0)
            {
                choices = new EventChoiceDefinition[rawChoices.Count];
                var seenChoiceIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawChoices.Count; i++)
                {
                    string itemPath = $"{choicesPath}[{i}]";
                    Dictionary<string, object> choiceObj = RequireObject(rawChoices[i], itemPath, sourceName);

                    string choiceId = RequireString(choiceObj, "choiceId", JoinPath(itemPath, "choiceId"), sourceName);
                    string trimmedId = choiceId.Trim();
                    if (!seenChoiceIds.Add(trimmedId))
                    {
                        throw new RoomDataValidationException(
                            $"Duplicate event choiceId '{trimmedId}'.",
                            JoinPath(itemPath, "choiceId"),
                            sourceName);
                    }

                    string label = RequireString(choiceObj, "label", JoinPath(itemPath, "label"), sourceName);
                    string requirementTag = OptionalNullableString(
                        choiceObj,
                        "requirementTag",
                        JoinPath(itemPath, "requirementTag"),
                        sourceName);

                    string resultTextsPath = JoinPath(itemPath, "resultTexts");
                    List<object> rawResultTexts = RequireArrayProperty(choiceObj, "resultTexts", resultTextsPath, sourceName);
                    if (rawResultTexts.Count == 0)
                    {
                        throw new RoomDataValidationException(
                            $"Event choice '{trimmedId}' requires at least one entry in 'resultTexts'.",
                            resultTextsPath,
                            sourceName);
                    }

                    var resultTexts = new string[rawResultTexts.Count];
                    for (int t = 0; t < rawResultTexts.Count; t++)
                    {
                        string textPath = $"{resultTextsPath}[{t}]";
                        if (!(rawResultTexts[t] is string text) || string.IsNullOrWhiteSpace(text))
                        {
                            throw new RoomDataValidationException(
                                $"Expected non-empty string at '{textPath}'.",
                                textPath,
                                sourceName);
                        }

                        resultTexts[t] = text.Trim();
                    }

                    IReadOnlyList<EventOutcomeDefinition> outcomes = ParseOptionalEventOutcomes(
                        choiceObj,
                        "outcomes",
                        JoinPath(itemPath, "outcomes"),
                        sourceName);

                    choices[i] = new EventChoiceDefinition(
                        choiceId: trimmedId,
                        label: label,
                        resultTexts: resultTexts,
                        outcomes: outcomes,
                        requirementTag: requirementTag);
                }
            }

            return new EventRoomPayload(bodyText, choices, dialogueTree);
        }

        private static DialogueTreeDefinition ParseOptionalDialogueTree(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return null;
            }

            Dictionary<string, object> treeObj = RequireObject(raw, prefix, sourceName);
            string startNodeId = RequireString(treeObj, "startNodeId", JoinPath(prefix, "startNodeId"), sourceName);
            string nodesPath = JoinPath(prefix, "nodes");
            List<object> rawNodes = RequireArrayProperty(treeObj, "nodes", nodesPath, sourceName);
            if (rawNodes.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Dialogue tree 'nodes' cannot be empty.",
                    nodesPath,
                    sourceName);
            }

            var nodes = new DialogueNodeDefinition[rawNodes.Count];
            for (int i = 0; i < rawNodes.Count; i++)
            {
                string nodePath = $"{nodesPath}[{i}]";
                Dictionary<string, object> nodeObj = RequireObject(rawNodes[i], nodePath, sourceName);
                string nodeId = RequireString(nodeObj, "nodeId", JoinPath(nodePath, "nodeId"), sourceName);
                string speakerName = OptionalNullableString(nodeObj, "speakerName", JoinPath(nodePath, "speakerName"), sourceName);
                string portraitKey = OptionalNullableString(nodeObj, "portraitKey", JoinPath(nodePath, "portraitKey"), sourceName);
                string text = RequireString(nodeObj, "text", JoinPath(nodePath, "text"), sourceName);
                string nextNodeId = OptionalNullableString(nodeObj, "nextNodeId", JoinPath(nodePath, "nextNodeId"), sourceName);
                IReadOnlyList<DialogueChoiceNode> choices = ParseOptionalDialogueChoices(
                    nodeObj,
                    "choices",
                    JoinPath(nodePath, "choices"),
                    sourceName);

                try
                {
                    nodes[i] = new DialogueNodeDefinition(
                        nodeId: nodeId,
                        text: text,
                        speakerName: speakerName,
                        portraitKey: portraitKey,
                        nextNodeId: nextNodeId,
                        choices: choices);
                }
                catch (RoomDataValidationException ex)
                {
                    throw new RoomDataValidationException(ex.Message, JoinPath(nodePath, ex.FieldPath), sourceName);
                }
            }

            try
            {
                return new DialogueTreeDefinition(startNodeId, nodes);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.Message, ex.FieldPath, sourceName);
            }
        }

        private static IReadOnlyList<DialogueChoiceNode> ParseOptionalDialogueChoices(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<DialogueChoiceNode>();
            }

            if (!(raw is List<object> array))
            {
                throw new RoomDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<DialogueChoiceNode>();
            }

            var choices = new DialogueChoiceNode[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string choicePath = $"{prefix}[{i}]";
                Dictionary<string, object> choiceObj = RequireObject(array[i], choicePath, sourceName);
                string choiceId = RequireString(choiceObj, "choiceId", JoinPath(choicePath, "choiceId"), sourceName);
                string label = RequireString(choiceObj, "label", JoinPath(choicePath, "label"), sourceName);
                string requirementTag = OptionalNullableString(choiceObj, "requirementTag", JoinPath(choicePath, "requirementTag"), sourceName);
                string nextNodeId = OptionalNullableString(choiceObj, "nextNodeId", JoinPath(choicePath, "nextNodeId"), sourceName);
                IReadOnlyList<EventOutcomeDefinition> outcomes = ParseOptionalEventOutcomes(
                    choiceObj,
                    "outcomes",
                    JoinPath(choicePath, "outcomes"),
                    sourceName);

                choices[i] = new DialogueChoiceNode(
                    choiceId: choiceId,
                    label: label,
                    requirementTag: requirementTag,
                    nextNodeId: nextNodeId,
                    outcomes: outcomes);
            }

            return Array.AsReadOnly(choices);
        }

        private static IReadOnlyList<EventOutcomeDefinition> ParseOptionalEventOutcomes(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<EventOutcomeDefinition>();
            }

            if (!(raw is List<object> array))
            {
                throw new RoomDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<EventOutcomeDefinition>();
            }

            var outcomes = new EventOutcomeDefinition[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> itemObj = RequireObject(array[i], itemPath, sourceName);
                EventOutcomeKind kind = RequireEnum<EventOutcomeKind>(itemObj, "kind", JoinPath(itemPath, "kind"), sourceName);
                string targetId = OptionalNullableString(itemObj, "targetId", JoinPath(itemPath, "targetId"), sourceName);
                double value = OptionalDouble(itemObj, "value", 0.0, JoinPath(itemPath, "value"), sourceName);

                if (kind == EventOutcomeKind.RedirectToRoom && string.IsNullOrWhiteSpace(targetId))
                {
                    throw new RoomDataValidationException(
                        "Event outcome with kind 'RedirectToRoom' requires a non-empty 'targetId'.",
                        JoinPath(itemPath, "targetId"),
                        sourceName);
                }

                outcomes[i] = new EventOutcomeDefinition(kind, targetId, value);
            }

            return Array.AsReadOnly(outcomes);
        }

        private static RewardRoomPayload ParseRewardPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName)
        {
            int buffChoiceCount = RequireInt(obj, "buffChoiceCount", JoinPath(prefix, "buffChoiceCount"), sourceName);
            double relicChance = OptionalDouble(obj, "relicChance", 0.0, JoinPath(prefix, "relicChance"), sourceName);
            int currencyMin = OptionalInt(obj, "currencyMin", 0, JoinPath(prefix, "currencyMin"), sourceName);
            int currencyMax = OptionalInt(obj, "currencyMax", currencyMin, JoinPath(prefix, "currencyMax"), sourceName);
            bool allowSkip = OptionalBool(obj, "allowSkip", true, JoinPath(prefix, "allowSkip"), sourceName);
            DialogueTreeDefinition dialogueTree = ParseOptionalDialogueTree(
                obj,
                "dialogueTree",
                JoinPath(prefix, "dialogueTree"),
                sourceName);

            try
            {
                return new RewardRoomPayload(buffChoiceCount, relicChance, currencyMin, currencyMax, allowSkip, dialogueTree);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.Message, ex.FieldPath, sourceName);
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

        private static bool IsNumericToken(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int start = (value[0] == '+' || value[0] == '-') ? 1 : 0;
            if (start >= value.Length)
            {
                return false;
            }

            for (int i = start; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static double? OptionalNullableDouble(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (!(raw is JsonNumber num))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a number or null.", path, sourceName);
            }

            if (!double.TryParse(num.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value)
                || double.IsInfinity(value))
            {
                throw new RoomDataValidationException($"Property '{key}' value '{num.Raw}' is not a valid finite number.", path, sourceName);
            }

            return value;
        }

        // ==================================================================
        // 字段读取辅助方法
        // ==================================================================

        private static string JoinPath(string prefix, string field)
        {
            return prefix == "$" ? field : $"{prefix}.{field}";
        }

        private static Dictionary<string, object> RequireObject(object raw, string path, string sourceName)
        {
            if (raw is Dictionary<string, object> dict)
            {
                return dict;
            }

            throw new RoomDataValidationException($"Expected JSON object at '{path}'.", path, sourceName);
        }

        private static Dictionary<string, object> RequireObjectProperty(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new RoomDataValidationException($"Missing required object property '{key}'.", path, sourceName);
            }

            return RequireObject(raw, path, sourceName);
        }

        private static List<object> RequireArrayProperty(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new RoomDataValidationException($"Missing required array property '{key}'.", path, sourceName);
            }

            if (!(raw is List<object> array))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a JSON array.", path, sourceName);
            }

            return array;
        }

        private static IReadOnlyList<string> ParseOptionalStringArray(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<string>();
            }

            if (!(raw is List<object> array))
            {
                throw new RoomDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new string[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                if (!(array[i] is string s) || string.IsNullOrWhiteSpace(s))
                {
                    throw new RoomDataValidationException($"Expected non-empty string at '{itemPath}'.", itemPath, sourceName);
                }

                list[i] = s.Trim();
            }

            return Array.AsReadOnly(list);
        }

        private static string RequireString(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new RoomDataValidationException($"Missing required string property '{key}'.", path, sourceName);
            }

            if (!(raw is string s))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a string.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(s))
            {
                throw new RoomDataValidationException($"Property '{key}' cannot be empty or whitespace.", path, sourceName);
            }

            return s;
        }

        private static string OptionalNullableString(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is string s)
            {
                return s;
            }

            throw new RoomDataValidationException($"Property '{key}' must be a string or null.", path, sourceName);
        }

        private static bool OptionalBool(
            Dictionary<string, object> obj,
            string key,
            bool defaultValue,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (raw is bool b)
            {
                return b;
            }

            throw new RoomDataValidationException($"Property '{key}' must be a boolean.", path, sourceName);
        }

        private static int RequireInt(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new RoomDataValidationException($"Missing required integer property '{key}'.", path, sourceName);
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        private static int OptionalInt(
            Dictionary<string, object> obj,
            string key,
            int defaultValue,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        private static int ParseIntValue(object raw, string key, string path, string sourceName)
        {
            if (!(raw is JsonNumber num) || !num.IsInteger)
            {
                throw new RoomDataValidationException($"Property '{key}' must be an integer.", path, sourceName);
            }

            if (!int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw new RoomDataValidationException($"Property '{key}' value '{num.Raw}' is out of Int32 range.", path, sourceName);
            }

            return value;
        }

        private static double OptionalDouble(
            Dictionary<string, object> obj,
            string key,
            double defaultValue,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (!(raw is JsonNumber num))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a number.", path, sourceName);
            }

            if (!double.TryParse(num.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value)
                || double.IsInfinity(value))
            {
                throw new RoomDataValidationException($"Property '{key}' value '{num.Raw}' is not a valid finite number.", path, sourceName);
            }

            return value;
        }

        private static TEnum RequireEnum<TEnum>(Dictionary<string, object> obj, string key, string path, string sourceName)
            where TEnum : struct
        {
            string raw = RequireString(obj, key, path, sourceName);
            if (!Enum.TryParse(raw.Trim(), ignoreCase: true, out TEnum parsed)
                || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new RoomDataValidationException(
                    $"Invalid {typeof(TEnum).Name} value '{raw}'.",
                    path,
                    sourceName);
            }

            return parsed;
        }

        private static TEnum OptionalEnum<TEnum>(
            Dictionary<string, object> obj,
            string key,
            TEnum defaultValue,
            string path,
            string sourceName)
            where TEnum : struct
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (!(raw is string text))
            {
                throw new RoomDataValidationException($"Property '{key}' must be a string or null.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return defaultValue;
            }

            if (!Enum.TryParse(text.Trim(), ignoreCase: true, out TEnum parsed)
                || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new RoomDataValidationException(
                    $"Invalid {typeof(TEnum).Name} value '{text}'.",
                    path,
                    sourceName);
            }

            return parsed;
        }

        // ==================================================================
        // 内部零依赖严格 JSON 解析器（对齐 CharacterDatabaseJsonLoader 风格）
        // ==================================================================

        private readonly struct JsonNumber
        {
            public readonly string Raw;
            public readonly bool IsInteger;

            public JsonNumber(string raw, bool isInteger)
            {
                Raw = raw;
                IsInteger = isInteger;
            }
        }

        private sealed class JsonParser
        {
            private readonly string _text;
            private readonly string _sourceName;
            private int _pos;

            public JsonParser(string text, string sourceName)
            {
                _text = text;
                _sourceName = sourceName;
                _pos = 0;
            }

            public object ParseRoot()
            {
                SkipWhitespace();
                object value = ParseValue();
                SkipWhitespace();
                if (_pos != _text.Length)
                {
                    throw new RoomDataValidationException(
                        $"Unexpected trailing token '{_text[_pos]}' at position {_pos}.",
                        "$",
                        _sourceName);
                }

                return value;
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _text.Length)
                {
                    throw new RoomDataValidationException("Unexpected end of JSON input.", "$", _sourceName);
                }

                char c = _text[_pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't':
                        ConsumeLiteral("true");
                        return true;
                    case 'f':
                        ConsumeLiteral("false");
                        return false;
                    case 'n':
                        ConsumeLiteral("null");
                        return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return ParseNumber();
                        }

                        throw new RoomDataValidationException(
                            $"Unexpected character '{c}' at position {_pos}.",
                            "$",
                            _sourceName);
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                _pos++; // '{'
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWhitespace();

                if (_pos < _text.Length && _text[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != '"')
                    {
                        throw new RoomDataValidationException(
                            $"Expected property name string at position {_pos}.",
                            "$",
                            _sourceName);
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':')
                    {
                        throw new RoomDataValidationException(
                            $"Expected ':' after property '{key}' at position {_pos}.",
                            key,
                            _sourceName);
                    }

                    _pos++; // ':'
                    object value = ParseValue();
                    if (dict.ContainsKey(key))
                    {
                        throw new RoomDataValidationException($"Duplicate JSON property '{key}'.", key, _sourceName);
                    }

                    dict[key] = value;
                    SkipWhitespace();

                    if (_pos >= _text.Length)
                    {
                        throw new RoomDataValidationException("Unterminated JSON object.", "$", _sourceName);
                    }

                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new RoomDataValidationException(
                            $"Expected ',' or '}}' at position {_pos}.",
                            "$",
                            _sourceName);
                    }

                    _pos++; // ','
                }
            }

            private List<object> ParseArray()
            {
                _pos++; // '['
                var list = new List<object>();
                SkipWhitespace();

                if (_pos < _text.Length && _text[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();

                    if (_pos >= _text.Length)
                    {
                        throw new RoomDataValidationException("Unterminated JSON array.", "$", _sourceName);
                    }

                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new RoomDataValidationException(
                            $"Expected ',' or ']' at position {_pos}.",
                            "$",
                            _sourceName);
                    }

                    _pos++; // ','
                }
            }

            private string ParseString()
            {
                _pos++; // '"'
                var sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    char c = _text[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }

                    if (c < 0x20)
                    {
                        throw new RoomDataValidationException(
                            $"Unescaped control character in string at position {_pos - 1}.",
                            "$",
                            _sourceName);
                    }

                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new RoomDataValidationException("Unterminated escape sequence in string.", "$", _sourceName);
                        }

                        char esc = _text[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _text.Length)
                                {
                                    throw new RoomDataValidationException("Incomplete unicode escape sequence.", "$", _sourceName);
                                }

                                string hex = _text.Substring(_pos, 4);
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                {
                                    throw new RoomDataValidationException($"Invalid unicode escape '\\u{hex}'.", "$", _sourceName);
                                }

                                sb.Append((char)codeUnit);
                                _pos += 4;
                                break;
                            default:
                                throw new RoomDataValidationException($"Invalid escape character '\\{esc}'.", "$", _sourceName);
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                throw new RoomDataValidationException("Unterminated JSON string.", "$", _sourceName);
            }

            private JsonNumber ParseNumber()
            {
                int start = _pos;
                bool isInteger = true;

                if (_text[_pos] == '-')
                {
                    _pos++;
                }

                if (_pos >= _text.Length || !IsDigit(_text[_pos]))
                {
                    throw new RoomDataValidationException($"Invalid number at position {start}.", "$", _sourceName);
                }

                if (_text[_pos] == '0')
                {
                    _pos++;
                }
                else
                {
                    while (_pos < _text.Length && IsDigit(_text[_pos]))
                    {
                        _pos++;
                    }
                }

                if (_pos < _text.Length && _text[_pos] == '.')
                {
                    isInteger = false;
                    _pos++;
                    if (_pos >= _text.Length || !IsDigit(_text[_pos]))
                    {
                        throw new RoomDataValidationException($"Invalid fractional number at position {start}.", "$", _sourceName);
                    }

                    while (_pos < _text.Length && IsDigit(_text[_pos]))
                    {
                        _pos++;
                    }
                }

                if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
                {
                    isInteger = false;
                    _pos++;
                    if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-'))
                    {
                        _pos++;
                    }

                    if (_pos >= _text.Length || !IsDigit(_text[_pos]))
                    {
                        throw new RoomDataValidationException($"Invalid exponent in number at position {start}.", "$", _sourceName);
                    }

                    while (_pos < _text.Length && IsDigit(_text[_pos]))
                    {
                        _pos++;
                    }
                }

                return new JsonNumber(_text.Substring(start, _pos - start), isInteger);
            }

            private void ConsumeLiteral(string literal)
            {
                if (_pos + literal.Length > _text.Length
                    || string.Compare(_text, _pos, literal, 0, literal.Length, StringComparison.Ordinal) != 0)
                {
                    throw new RoomDataValidationException($"Expected literal '{literal}' at position {_pos}.", "$", _sourceName);
                }

                _pos += literal.Length;
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private static bool IsDigit(char c)
            {
                return c >= '0' && c <= '9';
            }
        }
    }
}
