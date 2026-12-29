using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using StarGrid.Core.Combat;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Serialization;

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
    /// T56 单份 Event 房间 JSON 导入与严格校验结果（不可变快照，零引擎依赖）。
    /// </summary>
    public sealed class EventRoomImportResult
    {
        public bool Success { get; }
        public string SourceName { get; }
        public RoomDefinition Room { get; }
        public string Error { get; }
        public string ErrorFieldPath { get; }
        public IReadOnlyList<string> Warnings { get; }
        public bool HasWarnings => Warnings.Count > 0;

        public EventRoomImportResult(
            bool success,
            string sourceName,
            RoomDefinition room,
            string error,
            string errorFieldPath,
            IReadOnlyList<string> warnings)
        {
            Success = success;
            SourceName = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : sourceName.Trim();
            Room = room;
            Error = error ?? string.Empty;
            ErrorFieldPath = string.IsNullOrWhiteSpace(errorFieldPath) ? string.Empty : errorFieldPath.Trim();
            Warnings = warnings ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// T56 批量 Event 房间目录导入与校验报告（逐文件独立校验并汇总重复 roomId 与非阻断告警）。
    /// </summary>
    public sealed class EventRoomBatchImportResult
    {
        public RoomDatabase Database { get; }
        public IReadOnlyList<EventRoomImportResult> Entries { get; }
        public IReadOnlyList<string> Errors { get; }
        public IReadOnlyList<string> Warnings { get; }
        public int TotalFiles => Entries.Count;
        public int PassedCount { get; }
        public int FailedCount { get; }
        public bool AllPassed => FailedCount == 0 && Errors.Count == 0;
        public bool HasWarnings => Warnings.Count > 0;

        public EventRoomBatchImportResult(
            RoomDatabase database,
            IReadOnlyList<EventRoomImportResult> entries,
            IReadOnlyList<string> errors,
            IReadOnlyList<string> warnings,
            int passedCount,
            int failedCount)
        {
            Database = database ?? RoomDatabase.Empty;
            Entries = entries ?? Array.Empty<EventRoomImportResult>();
            Errors = errors ?? Array.Empty<string>();
            Warnings = warnings ?? Array.Empty<string>();
            PassedCount = passedCount;
            FailedCount = failedCount;
        }

        /// <summary>生成无禁用字符（零 U+25B6）的可读中文校验摘要报告。</summary>
        public string FormatSummary()
        {
            var sb = new StringBuilder();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "[EventDialogueTreeImporter] 共校验 {0} 份事件 JSON：通过 {1}，失败 {2}，非阻断告警 {3}。",
                TotalFiles,
                PassedCount,
                FailedCount,
                Warnings.Count);

            for (int i = 0; i < Errors.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [ERROR] ").Append(Errors[i]);
            }

            for (int i = 0; i < Warnings.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [WARN] ").Append(Warnings[i]);
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// 纯 C#、零外部依赖的房间 JSON 解析器与数据库加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 支持 Battle / Elite / Boss / Event / Reward / Shop / Rest 七类房间的严格 schema 校验、
    /// 对话树导入与校验、战斗房间规则防御性解析、JSON 往返序列化与目录/批量文本加载。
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
            return ParseRoomDefinitionWithDiagnostics(json, out _, sourceName, relicCatalog: null);
        }

        /// <summary>
        /// 从单份房间 JSON 文本解析并校验 <see cref="RoomDefinition"/>，同时通过 <paramref name="warnings"/> 输出非阻断防御性告警。
        /// </summary>
        public static RoomDefinition ParseRoomDefinitionWithDiagnostics(
            string json,
            out IReadOnlyList<string> warnings,
            string sourceName = null,
            RelicCatalog relicCatalog = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new RoomDataValidationException("Room JSON cannot be null or whitespace.", "$", sourceName);
            }

            try
            {
                var warningList = new List<string>();
                RelicCatalog effectiveRelicCatalog = relicCatalog ?? RelicCatalog.Default;
                Dictionary<string, object> root = SimpleJsonReader.ParseObject(json, sourceName);
                RoomDefinition definition = ParseRoomObject(root, "$", sourceName, warningList, effectiveRelicCatalog);
                warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());
                return definition;
            }
            catch (JsonReadException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, ex.SourceName);
            }
        }

        /// <summary>
        /// T56 单份 Event 房间 JSON 导入与严格校验入口：
        /// 校验 nodeType 必须为 Event、对话树结构无断链/重名/死循环、全文本无 U+25B6，并输出 GrantRelic / 孤立节点非阻断告警。
        /// </summary>
        public static EventRoomImportResult ImportEventRoom(
            string json,
            string sourceName = null,
            RelicCatalog relicCatalog = null)
        {
            try
            {
                RoomDefinition room = ParseRoomDefinitionWithDiagnostics(
                    json,
                    out IReadOnlyList<string> warnings,
                    sourceName,
                    relicCatalog);

                if (room.NodeType != MapNodeType.Event)
                {
                    var typeEx = new RoomDataValidationException(
                        $"Expected Event room (nodeType: 'Event'), got '{room.NodeType}'.",
                        "nodeType",
                        sourceName);
                    return new EventRoomImportResult(
                        success: false,
                        sourceName: sourceName,
                        room: null,
                        error: typeEx.Message,
                        errorFieldPath: typeEx.FieldPath,
                        warnings: warnings);
                }

                return new EventRoomImportResult(
                    success: true,
                    sourceName: sourceName,
                    room: room,
                    error: string.Empty,
                    errorFieldPath: string.Empty,
                    warnings: warnings);
            }
            catch (RoomDataValidationException ex)
            {
                return new EventRoomImportResult(
                    success: false,
                    sourceName: sourceName,
                    room: null,
                    error: ex.Message,
                    errorFieldPath: ex.FieldPath,
                    warnings: Array.Empty<string>());
            }
            catch (ArgumentException ex)
            {
                return new EventRoomImportResult(
                    success: false,
                    sourceName: sourceName,
                    room: null,
                    error: ex.Message,
                    errorFieldPath: "$",
                    warnings: Array.Empty<string>());
            }
        }

        /// <summary>
        /// T56 批量导入并校验目录下全部 Event 房间 JSON（逐文件收集全部报错与告警，不因单文件失败提前中断）。
        /// </summary>
        public static EventRoomBatchImportResult ImportEventRoomsFromDirectory(
            string directoryPath,
            string searchPattern = "*.json",
            bool recursive = false,
            RelicCatalog relicCatalog = null)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new RoomDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new RoomDataValidationException($"Event room directory not found: '{directoryPath}'.", "directoryPath");
            }

            string pattern = string.IsNullOrWhiteSpace(searchPattern) ? "*.json" : searchPattern.Trim();
            SearchOption option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] files = Directory.GetFiles(directoryPath, pattern, option);
            Array.Sort(files, StringComparer.Ordinal);

            RelicCatalog effectiveRelicCatalog = relicCatalog ?? RelicCatalog.Default;
            var entries = new List<EventRoomImportResult>(files.Length);
            var validRooms = new List<RoomDefinition>(files.Length);
            var seenRoomIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var allErrors = new List<string>();
            var allWarnings = new List<string>();
            int passedCount = 0;
            int failedCount = 0;

            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string fileName = Path.GetFileName(filePath);
                string json = File.ReadAllText(filePath, Utf8NoBom);
                EventRoomImportResult entry = ImportEventRoom(json, fileName, effectiveRelicCatalog);

                for (int w = 0; w < entry.Warnings.Count; w++)
                {
                    allWarnings.Add(entry.Warnings[w]);
                }

                if (!entry.Success)
                {
                    entries.Add(entry);
                    allErrors.Add(entry.Error);
                    failedCount++;
                    continue;
                }

                if (seenRoomIds.TryGetValue(entry.Room.RoomId, out string firstFile))
                {
                    var dupEx = new RoomDataValidationException(
                        $"Duplicate roomId '{entry.Room.RoomId}' (already defined in '{firstFile}').",
                        "roomId",
                        fileName);
                    var dupEntry = new EventRoomImportResult(
                        success: false,
                        sourceName: fileName,
                        room: null,
                        error: dupEx.Message,
                        errorFieldPath: dupEx.FieldPath,
                        warnings: entry.Warnings);
                    entries.Add(dupEntry);
                    allErrors.Add(dupEx.Message);
                    failedCount++;
                    continue;
                }

                seenRoomIds.Add(entry.Room.RoomId, fileName);
                validRooms.Add(entry.Room);
                entries.Add(entry);
                passedCount++;
            }

            RoomDatabase db = validRooms.Count == 0 ? RoomDatabase.Empty : new RoomDatabase(validRooms);
            return new EventRoomBatchImportResult(
                database: db,
                entries: entries.Count == 0 ? Array.Empty<EventRoomImportResult>() : Array.AsReadOnly(entries.ToArray()),
                errors: allErrors.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allErrors.ToArray()),
                warnings: allWarnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(allWarnings.ToArray()),
                passedCount: passedCount,
                failedCount: failedCount);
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
            out IReadOnlyList<string> warnings,
            RelicCatalog relicCatalog = null)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var rooms = new List<RoomDefinition>();
            var allWarnings = new List<string>();
            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                RoomDefinition room = ParseRoomDefinitionWithDiagnostics(
                    entry.Value,
                    out IReadOnlyList<string> roomWarnings,
                    entry.Key,
                    relicCatalog);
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
            return LoadFromDirectoryWithDiagnostics(directoryPath, out _, searchPattern, recursive, relicCatalog: null).Database;
        }

        /// <summary>
        /// 从本地目录读取全部房间 JSON 文件并返回 <see cref="RoomLoadResult"/>（含数据库与全部防御性解析告警）。
        /// </summary>
        public static RoomLoadResult LoadFromDirectoryWithDiagnostics(
            string directoryPath,
            out IReadOnlyList<string> warnings,
            string searchPattern = "*.json",
            bool recursive = true,
            RelicCatalog relicCatalog = null)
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

            RoomDatabase db = LoadFromNamedJsonTextsWithDiagnostics(namedTexts, out warnings, relicCatalog);
            return new RoomLoadResult(db, warnings);
        }

        // ==================================================================
        // 对象映射与严格字段校验
        // ==================================================================

        private static RoomDefinition ParseRoomObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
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
            string loreTag = OptionalNullableString(root, "loreTag", JoinPath(prefix, "loreTag"), sourceName);
            string eventThreadId = OptionalNullableString(root, "eventThreadId", JoinPath(prefix, "eventThreadId"), sourceName);
            IReadOnlyList<string> conditionTags = ParseOptionalStringArray(root, "conditionTags", JoinPath(prefix, "conditionTags"), sourceName);

            CombatRoomPayload combatPayload = null;
            EventRoomPayload eventPayload = null;
            RewardRoomPayload rewardPayload = null;
            ShopRoomPayload shopPayload = null;
            RestRoomPayload restPayload = null;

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
                    eventPayload = ParseEventPayload(eventObj, JoinPath(prefix, "event"), sourceName, warnings, relicCatalog);
                    break;

                case MapNodeType.Reward:
                    Dictionary<string, object> rewardObj = RequireObjectProperty(
                        root,
                        "reward",
                        JoinPath(prefix, "reward"),
                        sourceName);
                    rewardPayload = ParseRewardPayload(rewardObj, JoinPath(prefix, "reward"), sourceName, warnings, relicCatalog);
                    break;

                case MapNodeType.Shop:
                    Dictionary<string, object> shopObj = RequireObjectProperty(
                        root,
                        "shop",
                        JoinPath(prefix, "shop"),
                        sourceName);
                    shopPayload = ParseShopPayload(shopObj, JoinPath(prefix, "shop"), sourceName, warnings, relicCatalog);
                    break;

                case MapNodeType.Rest:
                    Dictionary<string, object> restObj = RequireObjectProperty(
                        root,
                        "rest",
                        JoinPath(prefix, "rest"),
                        sourceName);
                    restPayload = ParseRestPayload(restObj, JoinPath(prefix, "rest"), sourceName, warnings, relicCatalog);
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
                    schemaVersion: schemaVersion,
                    shopPayload: shopPayload,
                    restPayload: restPayload,
                    loreTag: loreTag,
                    eventThreadId: eventThreadId,
                    conditionTags: conditionTags);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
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
                bool matched = KeywordCatalog.Default.TryGetByDisplayName(kw, out _)
                    || KeywordCatalog.Default.TryGetById(kw, out _);
                if (!matched && !string.IsNullOrEmpty(kw))
                {
                    int dashIndex = kw.IndexOf('-');
                    if (dashIndex > 0)
                    {
                        string baseName = kw.Substring(0, dashIndex).Trim();
                        matched = KeywordCatalog.Default.TryGetByDisplayName(baseName, out _);
                    }
                }

                if (!matched)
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
                Dictionary<string, object> extraObj = SimpleJsonReader.RequireObject(rawExtra, extraPath, sourceName);
                foreach (KeyValuePair<string, object> kv in extraObj)
                {
                    string key = kv.Key.Trim();
                    string stringified = SimpleJsonReader.StringifyValue(kv.Value);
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
                string stringified = SimpleJsonReader.StringifyValue(kv.Value);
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

        private static EventRoomPayload ParseEventPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
        {
            DialogueTreeDefinition dialogueTree = ParseOptionalDialogueTree(
                obj,
                "dialogueTree",
                JoinPath(prefix, "dialogueTree"),
                sourceName,
                warnings,
                relicCatalog);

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
                    IReadOnlyList<string> choiceConditionTags = ParseOptionalStringArray(
                        choiceObj,
                        "conditionTags",
                        JoinPath(itemPath, "conditionTags"),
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
                        sourceName,
                        warnings,
                        relicCatalog);

                    try
                    {
                        choices[i] = new EventChoiceDefinition(
                            choiceId: trimmedId,
                            label: label,
                            resultTexts: resultTexts,
                            outcomes: outcomes,
                            requirementTag: requirementTag,
                            conditionTags: choiceConditionTags);
                    }
                    catch (RoomDataValidationException ex)
                    {
                        throw new RoomDataValidationException(ex.RawMessage, JoinPath(itemPath, ex.FieldPath), sourceName);
                    }
                }
            }

            try
            {
                return new EventRoomPayload(bodyText, choices, dialogueTree);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
            }
        }

        private static DialogueTreeDefinition ParseOptionalDialogueTree(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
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
                    sourceName,
                    warnings,
                    relicCatalog);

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
                    throw new RoomDataValidationException(ex.RawMessage, JoinPath(nodePath, ex.FieldPath), sourceName);
                }
            }

            DialogueTreeDefinition tree;
            try
            {
                tree = new DialogueTreeDefinition(startNodeId, nodes);
            }
            catch (RoomDataValidationException ex)
            {
                string scopedPath = ex.FieldPath.StartsWith("dialogueTree.", StringComparison.Ordinal)
                    ? JoinPath(prefix, ex.FieldPath.Substring("dialogueTree.".Length))
                    : (ex.FieldPath == "dialogueTree" ? prefix : JoinPath(prefix, ex.FieldPath));
                throw new RoomDataValidationException(ex.RawMessage, scopedPath, sourceName);
            }

            // 非阻断检查：提示从 startNodeId 无法抵达的孤立节点
            HashSet<string> reachable = tree.CollectReachableNodeIds();
            for (int i = 0; i < tree.Nodes.Count; i++)
            {
                DialogueNodeDefinition node = tree.Nodes[i];
                if (!reachable.Contains(node.NodeId))
                {
                    AddWarning(
                        warnings,
                        sourceName,
                        $"{nodesPath}[{i}].nodeId",
                        $"Dialogue node '{node.NodeId}' is unreachable from startNodeId '{tree.StartNodeId}'.");
                }
            }

            return tree;
        }

        private static IReadOnlyList<DialogueChoiceNode> ParseOptionalDialogueChoices(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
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
                IReadOnlyList<string> choiceConditionTags = ParseOptionalStringArray(
                    choiceObj,
                    "conditionTags",
                    JoinPath(choicePath, "conditionTags"),
                    sourceName);
                string nextNodeId = OptionalNullableString(choiceObj, "nextNodeId", JoinPath(choicePath, "nextNodeId"), sourceName);
                IReadOnlyList<EventOutcomeDefinition> outcomes = ParseOptionalEventOutcomes(
                    choiceObj,
                    "outcomes",
                    JoinPath(choicePath, "outcomes"),
                    sourceName,
                    warnings,
                    relicCatalog);

                try
                {
                    choices[i] = new DialogueChoiceNode(
                        choiceId: choiceId,
                        label: label,
                        requirementTag: requirementTag,
                        nextNodeId: nextNodeId,
                        outcomes: outcomes,
                        conditionTags: choiceConditionTags);
                }
                catch (RoomDataValidationException ex)
                {
                    throw new RoomDataValidationException(ex.RawMessage, JoinPath(choicePath, ex.FieldPath), sourceName);
                }
            }

            return Array.AsReadOnly(choices);
        }

        private static IReadOnlyList<EventOutcomeDefinition> ParseOptionalEventOutcomes(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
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

            RelicCatalog effectiveRelicCatalog = relicCatalog ?? RelicCatalog.Default;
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

                EventOutcomeDefinition outcome;
                try
                {
                    outcome = new EventOutcomeDefinition(kind, targetId, value);
                }
                catch (RoomDataValidationException ex)
                {
                    throw new RoomDataValidationException(ex.RawMessage, JoinPath(itemPath, ex.FieldPath), sourceName);
                }

                if (outcome.Kind == EventOutcomeKind.GrantRelic)
                {
                    if (string.IsNullOrEmpty(outcome.TargetId))
                    {
                        AddWarning(
                            warnings,
                            sourceName,
                            JoinPath(itemPath, "targetId"),
                            "Event outcome 'GrantRelic' has null or empty targetId; no relic can be granted at runtime.");
                    }
                    else if (effectiveRelicCatalog == null || !effectiveRelicCatalog.TryGetById(outcome.TargetId, out _))
                    {
                        AddWarning(
                            warnings,
                            sourceName,
                            JoinPath(itemPath, "targetId"),
                            $"Event outcome 'GrantRelic' references relic targetId '{outcome.TargetId}' which was not found in RelicCatalog; register the relic JSON in RelicCatalog before runtime use.");
                    }
                }

                outcomes[i] = outcome;
            }

            return Array.AsReadOnly(outcomes);
        }

        private static RewardRoomPayload ParseRewardPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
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
                sourceName,
                warnings,
                relicCatalog);

            try
            {
                return new RewardRoomPayload(buffChoiceCount, relicChance, currencyMin, currencyMax, allowSkip, dialogueTree);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
            }
        }

        private static ShopRoomPayload ParseShopPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
        {
            List<object> offersList = RequireArrayProperty(obj, "offers", JoinPath(prefix, "offers"), sourceName);
            var offers = new ShopItemOfferDefinition[offersList.Count];
            for (int i = 0; i < offersList.Count; i++)
            {
                string itemPath = $"{JoinPath(prefix, "offers")}[{i}]";
                if (!(offersList[i] is Dictionary<string, object> offerObj))
                {
                    throw new RoomDataValidationException(
                        $"Shop offer at index {i} must be a JSON object.",
                        itemPath,
                        sourceName);
                }

                string offerId = RequireString(offerObj, "offerId", JoinPath(itemPath, "offerId"), sourceName);
                string displayName = RequireString(offerObj, "displayName", JoinPath(itemPath, "displayName"), sourceName);
                string itemKind = RequireString(offerObj, "itemKind", JoinPath(itemPath, "itemKind"), sourceName);
                string targetId = OptionalNullableString(offerObj, "targetId", JoinPath(itemPath, "targetId"), sourceName);
                int price = RequireInt(offerObj, "price", JoinPath(itemPath, "price"), sourceName);
                int stock = OptionalInt(offerObj, "stock", 1, JoinPath(itemPath, "stock"), sourceName);
                string description = OptionalNullableString(offerObj, "description", JoinPath(itemPath, "description"), sourceName);
                IReadOnlyList<string> offerConditionTags = ParseOptionalStringArray(
                    offerObj,
                    "conditionTags",
                    JoinPath(itemPath, "conditionTags"),
                    sourceName);
                string loreText = OptionalNullableString(offerObj, "loreText", JoinPath(itemPath, "loreText"), sourceName);

                try
                {
                    offers[i] = new ShopItemOfferDefinition(offerId, displayName, itemKind, price, stock, targetId, description, offerConditionTags, loreText);
                }
                catch (RoomDataValidationException ex)
                {
                    throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
                }
            }

            int relicSlotCount = OptionalInt(obj, "relicSlotCount", 0, JoinPath(prefix, "relicSlotCount"), sourceName);
            int refreshCost = OptionalInt(obj, "refreshCost", 0, JoinPath(prefix, "refreshCost"), sourceName);
            bool allowSkip = OptionalBool(obj, "allowSkip", true, JoinPath(prefix, "allowSkip"), sourceName);
            DialogueTreeDefinition dialogueTree = ParseOptionalDialogueTree(
                obj,
                "dialogueTree",
                JoinPath(prefix, "dialogueTree"),
                sourceName,
                warnings,
                relicCatalog);

            try
            {
                return new ShopRoomPayload(offers, relicSlotCount, refreshCost, allowSkip, dialogueTree);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
            }
        }

        private static RestRoomPayload ParseRestPayload(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName,
            List<string> warnings,
            RelicCatalog relicCatalog)
        {
            List<object> optionsList = RequireArrayProperty(obj, "options", JoinPath(prefix, "options"), sourceName);
            var options = new RestOptionDefinition[optionsList.Count];
            for (int i = 0; i < optionsList.Count; i++)
            {
                string itemPath = $"{JoinPath(prefix, "options")}[{i}]";
                if (!(optionsList[i] is Dictionary<string, object> optionObj))
                {
                    throw new RoomDataValidationException(
                        $"Rest option at index {i} must be a JSON object.",
                        itemPath,
                        sourceName);
                }

                string optionId = RequireString(optionObj, "optionId", JoinPath(itemPath, "optionId"), sourceName);
                string displayName = RequireString(optionObj, "displayName", JoinPath(itemPath, "displayName"), sourceName);
                string actionKind = RequireString(optionObj, "actionKind", JoinPath(itemPath, "actionKind"), sourceName);
                string description = OptionalNullableString(optionObj, "description", JoinPath(itemPath, "description"), sourceName);
                double? value = OptionalNullableDouble(optionObj, "value", JoinPath(itemPath, "value"), sourceName);
                bool isEnabled = OptionalBool(optionObj, "isEnabled", true, JoinPath(itemPath, "isEnabled"), sourceName);
                IReadOnlyList<string> optionConditionTags = ParseOptionalStringArray(
                    optionObj,
                    "conditionTags",
                    JoinPath(itemPath, "conditionTags"),
                    sourceName);

                try
                {
                    options[i] = new RestOptionDefinition(optionId, displayName, actionKind, description, value, isEnabled, optionConditionTags);
                }
                catch (RoomDataValidationException ex)
                {
                    throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
                }
            }

            bool allowSkip = OptionalBool(obj, "allowSkip", true, JoinPath(prefix, "allowSkip"), sourceName);
            DialogueTreeDefinition dialogueTree = ParseOptionalDialogueTree(
                obj,
                "dialogueTree",
                JoinPath(prefix, "dialogueTree"),
                sourceName,
                warnings,
                relicCatalog);

            try
            {
                return new RestRoomPayload(options, allowSkip, dialogueTree);
            }
            catch (RoomDataValidationException ex)
            {
                throw new RoomDataValidationException(ex.RawMessage, ex.FieldPath, sourceName);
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

        // ==================================================================
        // 字段读取辅助方法（委托 SimpleJsonReader，外层统一包装为 RoomDataValidationException）
        // ==================================================================

        private static string JoinPath(string prefix, string field)
        {
            return SimpleJsonReader.JoinPath(prefix, field);
        }

        private static Dictionary<string, object> RequireObject(object raw, string path, string sourceName)
        {
            return SimpleJsonReader.RequireObject(raw, path, sourceName);
        }

        private static Dictionary<string, object> RequireObjectProperty(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.RequireObject(obj, key, path, sourceName);
        }

        private static List<object> RequireArrayProperty(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.RequireArray(obj, key, path, sourceName);
        }

        private static IReadOnlyList<string> ParseOptionalStringArray(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            return SimpleJsonReader.OptionalStringList(parent, propertyName, prefix, sourceName);
        }

        private static string RequireString(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            return SimpleJsonReader.RequireString(obj, key, path, sourceName);
        }

        private static string OptionalNullableString(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            return SimpleJsonReader.OptionalString(obj, key, null, path, sourceName);
        }

        private static bool OptionalBool(
            Dictionary<string, object> obj,
            string key,
            bool defaultValue,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.OptionalBool(obj, key, defaultValue, path, sourceName);
        }

        private static int RequireInt(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            return SimpleJsonReader.RequireInt(obj, key, path, sourceName);
        }

        private static int OptionalInt(
            Dictionary<string, object> obj,
            string key,
            int defaultValue,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.OptionalInt(obj, key, defaultValue, path, sourceName);
        }

        private static double OptionalDouble(
            Dictionary<string, object> obj,
            string key,
            double defaultValue,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.OptionalDouble(obj, key, defaultValue, path, sourceName);
        }

        private static double? OptionalNullableDouble(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            return SimpleJsonReader.OptionalNullableDouble(obj, key, path, sourceName);
        }

        private static TEnum RequireEnum<TEnum>(Dictionary<string, object> obj, string key, string path, string sourceName)
            where TEnum : struct
        {
            return SimpleJsonReader.RequireEnum<TEnum>(obj, key, path, sourceName);
        }

        private static TEnum OptionalEnum<TEnum>(
            Dictionary<string, object> obj,
            string key,
            TEnum defaultValue,
            string path,
            string sourceName)
            where TEnum : struct
        {
            return SimpleJsonReader.OptionalEnum(obj, key, defaultValue, path, sourceName);
        }

        // ==================================================================
        // T56 JSON 往返序列化（纯 C# 零外部依赖）
        // ==================================================================

        /// <summary>将 <see cref="RoomDefinition"/> 序列化为确定性 UTF-8 JSON 字符串（支持 Event dialogueTree 与七类房间往返）。</summary>
        public static string ToJson(RoomDefinition room, bool indented = true)
        {
            if (room == null)
            {
                throw new ArgumentNullException(nameof(room));
            }

            var writer = new RoomJsonWriter(indented);
            writer.BeginObject();
            writer.WriteProperty("schemaVersion", room.SchemaVersion);
            writer.WriteProperty("roomId", room.RoomId);
            writer.WriteProperty("displayName", room.DisplayName);
            writer.WriteProperty("nodeType", room.NodeType.ToString());
            writer.WriteProperty("layerMin", room.LayerMin);
            writer.WriteProperty("layerMax", room.LayerMax);
            writer.WriteProperty("weight", room.Weight);

            if (!string.IsNullOrEmpty(room.BgmKey))
            {
                writer.WriteProperty("bgmKey", room.BgmKey);
            }

            if (!string.IsNullOrEmpty(room.IntroDialogue))
            {
                writer.WriteProperty("introDialogue", room.IntroDialogue);
            }

            if (room.Tags.Count > 0)
            {
                WriteStringArrayProperty(writer, "tags", room.Tags);
            }

            if (!string.IsNullOrEmpty(room.LoreTag))
            {
                writer.WriteProperty("loreTag", room.LoreTag);
            }

            if (!string.IsNullOrEmpty(room.EventThreadId))
            {
                writer.WriteProperty("eventThreadId", room.EventThreadId);
            }

            WriteStringArrayProperty(writer, "conditionTags", room.ConditionTags);

            switch (room.NodeType)
            {
                case MapNodeType.Battle:
                case MapNodeType.Elite:
                case MapNodeType.Boss:
                    WriteCombatPayloadProperty(writer, room.CombatPayload);
                    break;
                case MapNodeType.Event:
                    WriteEventPayloadProperty(writer, room.EventPayload);
                    break;
                case MapNodeType.Reward:
                    WriteRewardPayloadProperty(writer, room.RewardPayload);
                    break;
                case MapNodeType.Shop:
                    WriteShopPayloadProperty(writer, room.ShopPayload);
                    break;
                case MapNodeType.Rest:
                    WriteRestPayloadProperty(writer, room.RestPayload);
                    break;
            }

            writer.EndObject();
            return writer.ToString();
        }

        private static void WriteCombatPayloadProperty(RoomJsonWriter writer, CombatRoomPayload payload)
        {
            writer.WritePropertyName("combat");
            writer.BeginObject();
            writer.WritePropertyName("enemySlots");
            writer.BeginArray();
            for (int i = 0; i < payload.EnemySlots.Count; i++)
            {
                CombatEnemySlot slot = payload.EnemySlots[i];
                writer.BeginObject();
                writer.WriteProperty("slotIndex", slot.SlotIndex);
                writer.WriteProperty("enemyUnitId", slot.EnemyUnitId);
                writer.EndObject();
            }
            writer.EndArray();
            writer.WriteProperty("rewardTier", payload.RewardTier.ToString());
            if (!string.IsNullOrEmpty(payload.BossPhaseProfileId))
            {
                writer.WriteProperty("bossPhaseProfileId", payload.BossPhaseProfileId);
            }
            if (payload.Rules.Count > 0)
            {
                writer.WritePropertyName("rules");
                writer.BeginArray();
                for (int i = 0; i < payload.Rules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = payload.Rules[i];
                    writer.BeginObject();
                    writer.WriteProperty("ruleId", rule.RuleId);
                    writer.WriteProperty("displayName", rule.DisplayName);
                    if (!string.IsNullOrEmpty(rule.Description))
                    {
                        writer.WriteProperty("description", rule.Description);
                    }
                    writer.WriteProperty("trigger", rule.RawTrigger);
                    if (!string.IsNullOrEmpty(rule.TargetScope))
                    {
                        writer.WriteProperty("targetScope", rule.TargetScope);
                    }
                    writer.WriteProperty("effectKind", rule.RawEffectKind);
                    if (rule.Value.HasValue)
                    {
                        writer.WriteProperty("value", rule.Value.Value);
                    }
                    if (rule.Element != ElementType.None)
                    {
                        writer.WriteProperty("element", rule.Element.ToString());
                    }
                    if (rule.Keywords.Count > 0)
                    {
                        WriteStringArrayProperty(writer, "keywords", rule.Keywords);
                    }
                    writer.WriteProperty("isEnabled", rule.IsEnabled);
                    if (rule.ExtraParams.Count > 0)
                    {
                        writer.WritePropertyName("extraParams");
                        writer.BeginObject();
                        foreach (KeyValuePair<string, string> kv in rule.ExtraParams)
                        {
                            writer.WriteProperty(kv.Key, kv.Value);
                        }
                        writer.EndObject();
                    }
                    writer.EndObject();
                }
                writer.EndArray();
            }
            writer.EndObject();
        }

        private static void WriteEventPayloadProperty(RoomJsonWriter writer, EventRoomPayload payload)
        {
            writer.WritePropertyName("event");
            writer.BeginObject();

            if (!string.IsNullOrEmpty(payload.BodyText) || !payload.HasDialogueTree)
            {
                writer.WriteProperty("bodyText", payload.BodyText);
            }

            if (payload.Choices.Count > 0 || !payload.HasDialogueTree)
            {
                writer.WritePropertyName("choices");
                writer.BeginArray();
                for (int i = 0; i < payload.Choices.Count; i++)
                {
                    EventChoiceDefinition choice = payload.Choices[i];
                    writer.BeginObject();
                    writer.WriteProperty("choiceId", choice.ChoiceId);
                    writer.WriteProperty("label", choice.Label);
                    writer.WriteNullableProperty("requirementTag", choice.RequirementTag);
                    WriteStringArrayProperty(writer, "conditionTags", choice.ConditionTags);
                    WriteStringArrayProperty(writer, "resultTexts", choice.ResultTexts);
                    WriteEventOutcomesProperty(writer, choice.Outcomes);
                    writer.EndObject();
                }
                writer.EndArray();
            }

            if (payload.HasDialogueTree)
            {
                WriteDialogueTreeProperty(writer, payload.DialogueTree);
            }

            writer.EndObject();
        }

        private static void WriteDialogueTreeProperty(RoomJsonWriter writer, DialogueTreeDefinition tree)
        {
            writer.WritePropertyName("dialogueTree");
            writer.BeginObject();
            writer.WriteProperty("startNodeId", tree.StartNodeId);
            writer.WritePropertyName("nodes");
            writer.BeginArray();
            for (int i = 0; i < tree.Nodes.Count; i++)
            {
                DialogueNodeDefinition node = tree.Nodes[i];
                writer.BeginObject();
                writer.WriteProperty("nodeId", node.NodeId);
                writer.WriteNullableProperty("speakerName", node.SpeakerName);
                writer.WriteNullableProperty("portraitKey", node.PortraitKey);
                writer.WriteProperty("text", node.Text);
                writer.WriteNullableProperty("nextNodeId", node.NextNodeId);
                writer.WritePropertyName("choices");
                writer.BeginArray();
                for (int c = 0; c < node.Choices.Count; c++)
                {
                    DialogueChoiceNode choice = node.Choices[c];
                    writer.BeginObject();
                    writer.WriteProperty("choiceId", choice.ChoiceId);
                    writer.WriteProperty("label", choice.Label);
                    if (!string.IsNullOrEmpty(choice.RequirementTag))
                    {
                        writer.WriteProperty("requirementTag", choice.RequirementTag);
                    }
                    WriteStringArrayProperty(writer, "conditionTags", choice.ConditionTags);
                    writer.WriteNullableProperty("nextNodeId", choice.NextNodeId);
                    WriteEventOutcomesProperty(writer, choice.Outcomes);
                    writer.EndObject();
                }
                writer.EndArray();
                writer.EndObject();
            }
            writer.EndArray();
            writer.EndObject();
        }

        private static void WriteEventOutcomesProperty(RoomJsonWriter writer, IReadOnlyList<EventOutcomeDefinition> outcomes)
        {
            writer.WritePropertyName("outcomes");
            writer.BeginArray();
            for (int i = 0; i < outcomes.Count; i++)
            {
                EventOutcomeDefinition outcome = outcomes[i];
                writer.BeginObject();
                writer.WriteProperty("kind", outcome.Kind.ToString());
                writer.WriteNullableProperty("targetId", outcome.TargetId);
                writer.WriteProperty("value", outcome.Value);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteRewardPayloadProperty(RoomJsonWriter writer, RewardRoomPayload payload)
        {
            writer.WritePropertyName("reward");
            writer.BeginObject();
            writer.WriteProperty("buffChoiceCount", payload.BuffChoiceCount);
            writer.WriteProperty("relicChance", payload.RelicChance);
            writer.WriteProperty("currencyMin", payload.CurrencyMin);
            writer.WriteProperty("currencyMax", payload.CurrencyMax);
            writer.WriteProperty("allowSkip", payload.AllowSkip);
            if (payload.HasDialogueTree)
            {
                WriteDialogueTreeProperty(writer, payload.DialogueTree);
            }
            writer.EndObject();
        }

        private static void WriteShopPayloadProperty(RoomJsonWriter writer, ShopRoomPayload payload)
        {
            writer.WritePropertyName("shop");
            writer.BeginObject();
            writer.WritePropertyName("offers");
            writer.BeginArray();
            for (int i = 0; i < payload.Offers.Count; i++)
            {
                ShopItemOfferDefinition offer = payload.Offers[i];
                writer.BeginObject();
                writer.WriteProperty("offerId", offer.OfferId);
                writer.WriteProperty("displayName", offer.DisplayName);
                writer.WriteProperty("itemKind", offer.ItemKind);
                writer.WriteNullableProperty("targetId", offer.TargetId);
                writer.WriteProperty("price", offer.Price);
                writer.WriteProperty("stock", offer.Stock);
                if (!string.IsNullOrEmpty(offer.Description))
                {
                    writer.WriteProperty("description", offer.Description);
                }
                if (offer.ConditionTags.Count > 0)
                {
                    WriteStringArrayProperty(writer, "conditionTags", offer.ConditionTags);
                }
                if (!string.IsNullOrEmpty(offer.LoreText))
                {
                    writer.WriteProperty("loreText", offer.LoreText);
                }
                writer.EndObject();
            }
            writer.EndArray();
            writer.WriteProperty("relicSlotCount", payload.RelicSlotCount);
            writer.WriteProperty("refreshCost", payload.RefreshCost);
            writer.WriteProperty("allowSkip", payload.AllowSkip);
            if (payload.DialogueTree != null)
            {
                WriteDialogueTreeProperty(writer, payload.DialogueTree);
            }
            writer.EndObject();
        }

        private static void WriteRestPayloadProperty(RoomJsonWriter writer, RestRoomPayload payload)
        {
            writer.WritePropertyName("rest");
            writer.BeginObject();
            writer.WritePropertyName("options");
            writer.BeginArray();
            for (int i = 0; i < payload.Options.Count; i++)
            {
                RestOptionDefinition opt = payload.Options[i];
                writer.BeginObject();
                writer.WriteProperty("optionId", opt.OptionId);
                writer.WriteProperty("displayName", opt.DisplayName);
                writer.WriteProperty("actionKind", opt.ActionKind);
                if (!string.IsNullOrEmpty(opt.Description))
                {
                    writer.WriteProperty("description", opt.Description);
                }
                if (opt.Value.HasValue)
                {
                    writer.WriteProperty("value", opt.Value.Value);
                }
                writer.WriteProperty("isEnabled", opt.IsEnabled);
                if (opt.ConditionTags.Count > 0)
                {
                    WriteStringArrayProperty(writer, "conditionTags", opt.ConditionTags);
                }
                writer.EndObject();
            }
            writer.EndArray();
            writer.WriteProperty("allowSkip", payload.AllowSkip);
            if (payload.DialogueTree != null)
            {
                WriteDialogueTreeProperty(writer, payload.DialogueTree);
            }
            writer.EndObject();
        }

        private static void WriteStringArrayProperty(
            RoomJsonWriter writer,
            string propertyName,
            IReadOnlyList<string> values)
        {
            writer.WritePropertyName(propertyName);
            writer.BeginArray();
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    writer.WriteStringValue(values[i]);
                }
            }
            writer.EndArray();
        }

        private sealed class RoomJsonWriter
        {
            private readonly StringBuilder _sb = new StringBuilder(512);
            private readonly bool _indented;
            private readonly Stack<ContainerState> _stack = new Stack<ContainerState>();
            private bool _pendingPropertyValue;

            private sealed class ContainerState
            {
                public readonly bool IsArray;
                public int ItemCount;

                public ContainerState(bool isArray)
                {
                    IsArray = isArray;
                }
            }

            public RoomJsonWriter(bool indented)
            {
                _indented = indented;
            }

            public void BeginObject()
            {
                PrepareValueSlot();
                _sb.Append('{');
                _stack.Push(new ContainerState(isArray: false));
            }

            public void EndObject()
            {
                ContainerState state = _stack.Pop();
                if (_indented && state.ItemCount > 0)
                {
                    _sb.Append('\n');
                    AppendIndent(_stack.Count);
                }
                _sb.Append('}');
            }

            public void BeginArray()
            {
                PrepareValueSlot();
                _sb.Append('[');
                _stack.Push(new ContainerState(isArray: true));
            }

            public void EndArray()
            {
                ContainerState state = _stack.Pop();
                if (_indented && state.ItemCount > 0)
                {
                    _sb.Append('\n');
                    AppendIndent(_stack.Count);
                }
                _sb.Append(']');
            }

            public void WritePropertyName(string name)
            {
                ContainerState state = _stack.Peek();
                if (state.ItemCount > 0)
                {
                    _sb.Append(',');
                }
                if (_indented)
                {
                    _sb.Append('\n');
                    AppendIndent(_stack.Count);
                }
                AppendEscapedString(name);
                _sb.Append(_indented ? ": " : ":");
                state.ItemCount++;
                _pendingPropertyValue = true;
            }

            public void WriteProperty(string name, string value)
            {
                WritePropertyName(name);
                WriteStringValue(value);
            }

            public void WriteNullableProperty(string name, string value)
            {
                WritePropertyName(name);
                if (value == null)
                {
                    PrepareValueSlot();
                    _sb.Append("null");
                }
                else
                {
                    WriteStringValue(value);
                }
            }

            public void WriteProperty(string name, int value)
            {
                WritePropertyName(name);
                PrepareValueSlot();
                _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            }

            public void WriteProperty(string name, double value)
            {
                WritePropertyName(name);
                PrepareValueSlot();
                _sb.Append(value.ToString("G17", CultureInfo.InvariantCulture));
            }

            public void WriteProperty(string name, bool value)
            {
                WritePropertyName(name);
                PrepareValueSlot();
                _sb.Append(value ? "true" : "false");
            }

            public void WriteStringValue(string value)
            {
                PrepareValueSlot();
                AppendEscapedString(value ?? string.Empty);
            }

            public override string ToString()
            {
                return _sb.ToString();
            }

            private void PrepareValueSlot()
            {
                if (_pendingPropertyValue)
                {
                    _pendingPropertyValue = false;
                    return;
                }

                if (_stack.Count > 0 && _stack.Peek().IsArray)
                {
                    ContainerState state = _stack.Peek();
                    if (state.ItemCount > 0)
                    {
                        _sb.Append(',');
                    }
                    if (_indented)
                    {
                        _sb.Append('\n');
                        AppendIndent(_stack.Count);
                    }
                    state.ItemCount++;
                }
            }

            private void AppendIndent(int level)
            {
                for (int i = 0; i < level; i++)
                {
                    _sb.Append("  ");
                }
            }

            private void AppendEscapedString(string value)
            {
                _sb.Append('"');
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': _sb.Append("\\\""); break;
                        case '\\': _sb.Append("\\\\"); break;
                        case '\b': _sb.Append("\\b"); break;
                        case '\f': _sb.Append("\\f"); break;
                        case '\n': _sb.Append("\\n"); break;
                        case '\r': _sb.Append("\\r"); break;
                        case '\t': _sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                _sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                _sb.Append(c);
                            }
                            break;
                    }
                }
                _sb.Append('"');
            }
        }
    }
}
