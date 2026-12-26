using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 纯 C#、零外部依赖的角色 JSON 序列化器与数据库加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// 支持单角色 JSON 读写、批量 JSON 文本加载与目录加载，完整保留 T22 可空覆写与 null 回退语义。
    /// </summary>
    public static class CharacterDatabaseJsonLoader
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>将单条 <see cref="CharacterProfileDto"/> 序列化为确定性 UTF-8 JSON 字符串。</summary>
        public static string ToJson(CharacterProfileDto dto, bool indented = true)
        {
            if (dto == null)
            {
                throw new ArgumentNullException(nameof(dto));
            }

            var writer = new JsonWriter(indented);
            writer.BeginObject();
            writer.WriteProperty("schemaVersion", dto.SchemaVersion);
            writer.WriteProperty("unitId", dto.UnitId);
            writer.WriteProperty("displayName", dto.DisplayName);
            writer.WriteProperty("title", dto.Title);
            writer.WriteProperty("teamSide", dto.TeamSide.ToString());
            writer.WriteProperty("isPlayerRoster", dto.IsPlayerRoster);
            writer.WriteProperty("roleType", dto.RoleType.ToString());
            if (dto.AdvancedRoleFlags != AdvancedRoleFlags.None)
            {
                writer.WriteProperty("advancedRoleFlags", dto.AdvancedRoleFlags.ToString());
            }
            writer.WriteProperty("rarity", dto.Rarity.ToString());
            writer.WriteProperty("element", dto.Element.ToString());
            writer.WriteProperty("maxHp", dto.MaxHp);
            writer.WriteProperty("attack", dto.Attack);
            writer.WriteProperty("defense", dto.Defense);
            writer.WriteProperty("speed", dto.Speed);

            writer.WritePropertyName("basicAttack");
            writer.BeginObject();
            writer.WriteProperty("name", dto.BasicAttack.Name);
            writer.WriteProperty("description", dto.BasicAttack.Description);
            writer.WriteProperty("multiplier", dto.BasicAttack.Multiplier);
            if (dto.BasicAttack.Effects.Count > 0)
            {
                WriteEffectsProperty(writer, "effects", dto.BasicAttack.Effects);
            }
            writer.EndObject();

            writer.WritePropertyName("ultimate");
            writer.BeginObject();
            writer.WriteProperty("name", dto.Ultimate.Name);
            writer.WriteProperty("description", dto.Ultimate.Description);
            writer.WriteProperty("multiplier", dto.Ultimate.Multiplier);
            if (dto.Ultimate.Effects.Count > 0)
            {
                WriteEffectsProperty(writer, "effects", dto.Ultimate.Effects);
            }
            writer.EndObject();

            writer.WritePropertyName("passive");
            writer.BeginObject();
            writer.WriteNullableProperty("name", dto.Passive.Name);
            writer.WriteNullableProperty("roleLayer", dto.Passive.RoleLayer);
            writer.WriteProperty("persistentLayer", dto.Passive.PersistentLayer);
            writer.WriteProperty("triggerLayer", dto.Passive.TriggerLayer);
            if (dto.Passive.Effects.Count > 0)
            {
                WriteEffectsProperty(writer, "effects", dto.Passive.Effects);
            }
            writer.EndObject();

            writer.WriteNullableProperty("critRate", dto.CritRate);
            writer.WriteNullableProperty("critResist", dto.CritResist);
            writer.WriteNullableProperty("blockRate", dto.BlockRate);
            writer.WriteNullableProperty("pierceRate", dto.PierceRate);
            writer.WriteNullableProperty("maxUltimatePoints", dto.MaxUltimatePoints);

            writer.WritePropertyName("customKeywords");
            writer.BeginArray();
            for (int i = 0; i < dto.CustomKeywords.Count; i++)
            {
                CustomKeywordDto kw = dto.CustomKeywords[i];
                writer.BeginObject();
                writer.WriteProperty("name", kw.Name);
                writer.WriteProperty("description", kw.Description);
                writer.EndObject();
            }
            writer.EndArray();

            if (dto.Effects.Count > 0)
            {
                WriteEffectsProperty(writer, "effects", dto.Effects);
            }

            writer.EndObject();
            return writer.ToString();
        }

        private static void WriteEffectsProperty(
            JsonWriter writer,
            string propertyName,
            IReadOnlyList<CharacterEffectEntryDto> effects)
        {
            writer.WritePropertyName(propertyName);
            writer.BeginArray();
            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                writer.BeginObject();
                writer.WriteProperty("trigger", entry.Trigger);
                writer.WriteNullableProperty("condition", entry.Condition);
                writer.WriteProperty("target", entry.Target);
                writer.WriteProperty("effect", entry.Effect);
                writer.WriteNullableProperty("value", entry.Value);
                writer.WriteProperty("element", entry.Element.ToString());
                writer.WritePropertyName("keywords");
                writer.BeginArray();
                for (int k = 0; k < entry.Keywords.Count; k++)
                {
                    writer.WriteStringValue(entry.Keywords[k]);
                }
                writer.EndArray();
                writer.EndObject();
            }
            writer.EndArray();
        }

        /// <summary>从单角色 JSON 文本严格反序列化并校验 <see cref="CharacterProfileDto"/>。</summary>
        public static CharacterProfileDto ParseProfileDto(string json, string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new CharacterDataValidationException("Character JSON cannot be null or whitespace.", "$", sourceName);
            }

            var parser = new JsonParser(json, sourceName);
            object rootObj = parser.ParseRoot();
            Dictionary<string, object> root = RequireObject(rootObj, "$", sourceName);
            return ParseProfileObject(root, "$", sourceName);
        }

        /// <summary>非抛异常版本的单角色 JSON 解析器。</summary>
        public static bool TryParseProfileDto(
            string json,
            out CharacterProfileDto dto,
            out string error,
            string sourceName = null)
        {
            try
            {
                dto = ParseProfileDto(json, sourceName);
                error = string.Empty;
                return true;
            }
            catch (CharacterDataValidationException ex)
            {
                dto = null;
                error = ex.Message;
                return false;
            }
            catch (ArgumentException ex)
            {
                dto = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 从多份单角色 JSON 文本构建内存 <see cref="CharacterDatabase"/>。
        /// 每份文本对应一个单角色 JSON 对象（与 Assets/Resources/Data/Characters/&lt;unitId&gt;.json 一一对应）。
        /// </summary>
        public static CharacterDatabase LoadFromJsonTexts(IEnumerable<string> jsonTexts)
        {
            if (jsonTexts == null)
            {
                throw new ArgumentNullException(nameof(jsonTexts));
            }

            var dtos = new List<CharacterProfileDto>();
            int index = 0;
            foreach (string json in jsonTexts)
            {
                dtos.Add(ParseProfileDto(json, $"json[{index}]"));
                index++;
            }

            return new CharacterDatabase(dtos);
        }

        /// <summary>
        /// 从带来源名的 (sourceName, jsonText) 集合构建内存 <see cref="CharacterDatabase"/>，报错时精确指向文件名。
        /// </summary>
        public static CharacterDatabase LoadFromNamedJsonTexts(IEnumerable<KeyValuePair<string, string>> namedJsonTexts)
        {
            if (namedJsonTexts == null)
            {
                throw new ArgumentNullException(nameof(namedJsonTexts));
            }

            var dtos = new List<CharacterProfileDto>();
            foreach (KeyValuePair<string, string> entry in namedJsonTexts)
            {
                dtos.Add(ParseProfileDto(entry.Value, entry.Key));
            }

            return new CharacterDatabase(dtos);
        }

        /// <summary>从本地目录读取全部单角色 JSON 文件并构建 <see cref="CharacterDatabase"/>（按文件名 Ordinal 排序）。</summary>
        public static CharacterDatabase LoadFromDirectory(string directoryPath, string searchPattern = "*.json")
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new CharacterDataValidationException("Directory path cannot be null or whitespace.", "directoryPath");
            }

            if (!Directory.Exists(directoryPath))
            {
                throw new CharacterDataValidationException($"Character directory not found: '{directoryPath}'.", "directoryPath");
            }

            string pattern = string.IsNullOrWhiteSpace(searchPattern) ? "*.json" : searchPattern.Trim();
            string[] files = Directory.GetFiles(directoryPath, pattern, SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);

            var dtos = new List<CharacterProfileDto>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string fileName = Path.GetFileName(filePath);
                string json = File.ReadAllText(filePath, Utf8NoBom);
                dtos.Add(ParseProfileDto(json, fileName));
            }

            return new CharacterDatabase(dtos);
        }

        /// <summary>将数据库内全部角色逐个导出为 &lt;unitId&gt;.json 文件（UTF-8 无 BOM）。</summary>
        public static void ExportToDirectory(CharacterDatabase database, string directoryPath, bool indented = true)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new ArgumentException("Directory path cannot be null or whitespace.", nameof(directoryPath));
            }

            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            IReadOnlyList<CharacterProfileDto> dtos = database.AllDtos;
            for (int i = 0; i < dtos.Count; i++)
            {
                CharacterProfileDto dto = dtos[i];
                string filePath = Path.Combine(directoryPath, dto.UnitId + ".json");
                string json = ToJson(dto, indented);
                File.WriteAllText(filePath, json, Utf8NoBom);
            }
        }

        // ==================================================================
        // 对象映射与严格字段校验
        // ==================================================================

        private static CharacterProfileDto ParseProfileObject(
            Dictionary<string, object> root,
            string prefix,
            string sourceName)
        {
            int schemaVersion = OptionalInt(root, "schemaVersion", CharacterProfileDto.CurrentSchemaVersion, JoinPath(prefix, "schemaVersion"), sourceName);
            string unitId = RequireString(root, "unitId", JoinPath(prefix, "unitId"), sourceName);
            string displayName = RequireString(root, "displayName", JoinPath(prefix, "displayName"), sourceName);
            string title = RequireString(root, "title", JoinPath(prefix, "title"), sourceName);
            TeamSide teamSide = OptionalEnum(root, "teamSide", TeamSide.Player, JoinPath(prefix, "teamSide"), sourceName);
            bool? isPlayerRoster = OptionalNullableBool(root, "isPlayerRoster", JoinPath(prefix, "isPlayerRoster"), sourceName);
            RoleType roleType = RequireEnum<RoleType>(root, "roleType", JoinPath(prefix, "roleType"), sourceName);
            AdvancedRoleFlags advancedRoleFlags = OptionalAdvancedRoleFlags(
                root,
                "advancedRoleFlags",
                JoinPath(prefix, "advancedRoleFlags"),
                sourceName);
            RarityTier rarity = OptionalRarity(root, "rarity", RarityTier.OneStar, JoinPath(prefix, "rarity"), sourceName);
            ElementType element = OptionalEnum(root, "element", ElementType.None, JoinPath(prefix, "element"), sourceName);

            int maxHp = RequireInt(root, "maxHp", JoinPath(prefix, "maxHp"), sourceName);
            int attack = RequireInt(root, "attack", JoinPath(prefix, "attack"), sourceName);
            int defense = RequireInt(root, "defense", JoinPath(prefix, "defense"), sourceName);
            int speed = RequireInt(root, "speed", JoinPath(prefix, "speed"), sourceName);

            BasicAttackDto basicAttack = ParseBasicAttack(
                RequireObjectProperty(root, "basicAttack", JoinPath(prefix, "basicAttack"), sourceName),
                JoinPath(prefix, "basicAttack"),
                sourceName);

            UltimateDto ultimate = ParseUltimate(
                RequireObjectProperty(root, "ultimate", JoinPath(prefix, "ultimate"), sourceName),
                JoinPath(prefix, "ultimate"),
                sourceName);

            PassiveLayersDto passive = ParseOptionalPassive(
                root,
                "passive",
                JoinPath(prefix, "passive"),
                sourceName);

            double? critRate = OptionalNullableDouble(root, "critRate", JoinPath(prefix, "critRate"), sourceName);
            double? critResist = OptionalNullableDouble(root, "critResist", JoinPath(prefix, "critResist"), sourceName);
            double? blockRate = OptionalNullableDouble(root, "blockRate", JoinPath(prefix, "blockRate"), sourceName);
            double? pierceRate = OptionalNullableDouble(root, "pierceRate", JoinPath(prefix, "pierceRate"), sourceName);
            int? maxUltimatePoints = OptionalNullableInt(root, "maxUltimatePoints", JoinPath(prefix, "maxUltimatePoints"), sourceName);

            IReadOnlyList<CustomKeywordDto> customKeywords = ParseOptionalCustomKeywords(
                root,
                "customKeywords",
                JoinPath(prefix, "customKeywords"),
                sourceName);

            IReadOnlyList<CharacterEffectEntryDto> rootEffects = ParseOptionalEffects(
                root,
                "effects",
                JoinPath(prefix, "effects"),
                sourceName);

            try
            {
                return new CharacterProfileDto(
                    unitId: unitId,
                    displayName: displayName,
                    title: title,
                    roleType: roleType,
                    rarity: rarity,
                    maxHp: maxHp,
                    attack: attack,
                    defense: defense,
                    speed: speed,
                    basicAttack: basicAttack,
                    ultimate: ultimate,
                    passive: passive,
                    element: element,
                    critRate: critRate,
                    critResist: critResist,
                    blockRate: blockRate,
                    pierceRate: pierceRate,
                    maxUltimatePoints: maxUltimatePoints,
                    customKeywords: customKeywords,
                    teamSide: teamSide,
                    isPlayerRoster: isPlayerRoster,
                    schemaVersion: schemaVersion,
                    effects: rootEffects,
                    advancedRoleFlags: advancedRoleFlags);
            }
            catch (ArgumentException ex)
            {
                throw new CharacterDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static BasicAttackDto ParseBasicAttack(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName)
        {
            string name = RequireString(obj, "name", JoinPath(prefix, "name"), sourceName);
            string description = RequireString(obj, "description", JoinPath(prefix, "description"), sourceName);
            double multiplier = OptionalDouble(obj, "multiplier", 1.0, JoinPath(prefix, "multiplier"), sourceName);
            IReadOnlyList<CharacterEffectEntryDto> effects = ParseOptionalEffects(
                obj,
                "effects",
                JoinPath(prefix, "effects"),
                sourceName);

            try
            {
                return new BasicAttackDto(name, description, multiplier, effects);
            }
            catch (ArgumentException ex)
            {
                throw new CharacterDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static UltimateDto ParseUltimate(
            Dictionary<string, object> obj,
            string prefix,
            string sourceName)
        {
            string name = RequireString(obj, "name", JoinPath(prefix, "name"), sourceName);
            string description = RequireString(obj, "description", JoinPath(prefix, "description"), sourceName);
            double multiplier = OptionalDouble(obj, "multiplier", 1.0, JoinPath(prefix, "multiplier"), sourceName);
            IReadOnlyList<CharacterEffectEntryDto> effects = ParseOptionalEffects(
                obj,
                "effects",
                JoinPath(prefix, "effects"),
                sourceName);

            try
            {
                return new UltimateDto(name, description, multiplier, effects);
            }
            catch (ArgumentException ex)
            {
                throw new CharacterDataValidationException(ex.Message, prefix, sourceName);
            }
        }

        private static PassiveLayersDto ParseOptionalPassive(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return PassiveLayersDto.Empty;
            }

            Dictionary<string, object> obj = RequireObject(raw, prefix, sourceName);
            string name = OptionalNullableString(obj, "name", JoinPath(prefix, "name"), sourceName);
            string roleLayer = OptionalNullableString(obj, "roleLayer", JoinPath(prefix, "roleLayer"), sourceName);
            string persistentLayer = OptionalNullableString(obj, "persistentLayer", JoinPath(prefix, "persistentLayer"), sourceName);
            string triggerLayer = OptionalNullableString(obj, "triggerLayer", JoinPath(prefix, "triggerLayer"), sourceName);
            IReadOnlyList<CharacterEffectEntryDto> effects = ParseOptionalEffects(
                obj,
                "effects",
                JoinPath(prefix, "effects"),
                sourceName);

            return new PassiveLayersDto(name, roleLayer, persistentLayer, triggerLayer, effects);
        }

        private static IReadOnlyList<CharacterEffectEntryDto> ParseOptionalEffects(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<CharacterEffectEntryDto>();
            }

            if (!(raw is List<object> array))
            {
                throw new CharacterDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<CharacterEffectEntryDto>();
            }

            var list = new CharacterEffectEntryDto[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> itemObj = RequireObject(array[i], itemPath, sourceName);
                string trigger = RequireString(itemObj, "trigger", JoinPath(itemPath, "trigger"), sourceName);
                string condition = OptionalNullableString(itemObj, "condition", JoinPath(itemPath, "condition"), sourceName);
                string target = RequireString(itemObj, "target", JoinPath(itemPath, "target"), sourceName);
                string effect = RequireString(itemObj, "effect", JoinPath(itemPath, "effect"), sourceName);
                double? value = OptionalNullableDouble(itemObj, "value", JoinPath(itemPath, "value"), sourceName);
                ElementType element = OptionalEnum(itemObj, "element", ElementType.None, JoinPath(itemPath, "element"), sourceName);
                IReadOnlyList<string> keywords = ParseOptionalStringArray(itemObj, "keywords", JoinPath(itemPath, "keywords"), sourceName);

                try
                {
                    list[i] = new CharacterEffectEntryDto(
                        trigger: trigger,
                        target: target,
                        effect: effect,
                        condition: condition,
                        value: value,
                        element: element,
                        keywords: keywords);
                }
                catch (ArgumentException ex)
                {
                    throw new CharacterDataValidationException(ex.Message, itemPath, sourceName);
                }
            }

            return Array.AsReadOnly(list);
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
                throw new CharacterDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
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
                    throw new CharacterDataValidationException($"Expected non-empty string at '{itemPath}'.", itemPath, sourceName);
                }

                list[i] = s.Trim();
            }

            return Array.AsReadOnly(list);
        }

        private static IReadOnlyList<CustomKeywordDto> ParseOptionalCustomKeywords(
            Dictionary<string, object> parent,
            string propertyName,
            string prefix,
            string sourceName)
        {
            if (!parent.TryGetValue(propertyName, out object raw) || raw == null)
            {
                return Array.Empty<CustomKeywordDto>();
            }

            if (!(raw is List<object> array))
            {
                throw new CharacterDataValidationException($"Expected JSON array at '{prefix}'.", prefix, sourceName);
            }

            if (array.Count == 0)
            {
                return Array.Empty<CustomKeywordDto>();
            }

            var list = new CustomKeywordDto[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{prefix}[{i}]";
                Dictionary<string, object> itemObj = RequireObject(array[i], itemPath, sourceName);
                string name = RequireString(itemObj, "name", JoinPath(itemPath, "name"), sourceName);
                string description = RequireString(itemObj, "description", JoinPath(itemPath, "description"), sourceName);

                try
                {
                    list[i] = new CustomKeywordDto(name, description);
                }
                catch (ArgumentException ex)
                {
                    throw new CharacterDataValidationException(ex.Message, itemPath, sourceName);
                }
            }

            return Array.AsReadOnly(list);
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

            throw new CharacterDataValidationException($"Expected JSON object at '{path}'.", path, sourceName);
        }

        private static Dictionary<string, object> RequireObjectProperty(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new CharacterDataValidationException($"Missing required object property '{key}'.", path, sourceName);
            }

            return RequireObject(raw, path, sourceName);
        }

        private static string RequireString(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new CharacterDataValidationException($"Missing required string property '{key}'.", path, sourceName);
            }

            if (!(raw is string s))
            {
                throw new CharacterDataValidationException($"Property '{key}' must be a string.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(s))
            {
                throw new CharacterDataValidationException($"Property '{key}' cannot be empty or whitespace.", path, sourceName);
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

            throw new CharacterDataValidationException($"Property '{key}' must be a string or null.", path, sourceName);
        }

        private static bool? OptionalNullableBool(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is bool b)
            {
                return b;
            }

            throw new CharacterDataValidationException($"Property '{key}' must be a boolean or null.", path, sourceName);
        }

        private static int RequireInt(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new CharacterDataValidationException($"Missing required integer property '{key}'.", path, sourceName);
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        private static int OptionalInt(Dictionary<string, object> obj, string key, int defaultValue, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        private static int? OptionalNullableInt(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        private static int ParseIntValue(object raw, string key, string path, string sourceName)
        {
            if (!(raw is JsonNumber num) || !num.IsInteger)
            {
                throw new CharacterDataValidationException($"Property '{key}' must be an integer.", path, sourceName);
            }

            if (!int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw new CharacterDataValidationException($"Property '{key}' value '{num.Raw}' is out of Int32 range.", path, sourceName);
            }

            return value;
        }

        private static double OptionalDouble(Dictionary<string, object> obj, string key, double defaultValue, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            return ParseDoubleValue(raw, key, path, sourceName);
        }

        private static double? OptionalNullableDouble(Dictionary<string, object> obj, string key, string path, string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            return ParseDoubleValue(raw, key, path, sourceName);
        }

        private static double ParseDoubleValue(object raw, string key, string path, string sourceName)
        {
            if (!(raw is JsonNumber num))
            {
                throw new CharacterDataValidationException($"Property '{key}' must be a number.", path, sourceName);
            }

            if (!double.TryParse(num.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value)
                || double.IsInfinity(value))
            {
                throw new CharacterDataValidationException($"Property '{key}' value '{num.Raw}' is not a valid finite number.", path, sourceName);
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
                throw new CharacterDataValidationException(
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
                throw new CharacterDataValidationException($"Property '{key}' must be a string or null.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return defaultValue;
            }

            if (!Enum.TryParse(text.Trim(), ignoreCase: true, out TEnum parsed)
                || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new CharacterDataValidationException(
                    $"Invalid {typeof(TEnum).Name} value '{text}'.",
                    path,
                    sourceName);
            }

            return parsed;
        }

        private static AdvancedRoleFlags OptionalAdvancedRoleFlags(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return AdvancedRoleFlags.None;
            }

            if (raw is string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return AdvancedRoleFlags.None;
                }

                if (!Enum.TryParse(text.Trim(), ignoreCase: true, out AdvancedRoleFlags parsed)
                    || !AdvancedRoleFlagsUtility.IsValid(parsed))
                {
                    throw new CharacterDataValidationException(
                        $"Invalid AdvancedRoleFlags value '{text}'.",
                        path,
                        sourceName);
                }

                return parsed;
            }

            if (raw is List<object> array)
            {
                AdvancedRoleFlags combined = AdvancedRoleFlags.None;
                for (int i = 0; i < array.Count; i++)
                {
                    string itemPath = $"{path}[{i}]";
                    if (!(array[i] is string flagText) || string.IsNullOrWhiteSpace(flagText))
                    {
                        throw new CharacterDataValidationException(
                            $"Expected non-empty AdvancedRoleFlags string at '{itemPath}'.",
                            itemPath,
                            sourceName);
                    }

                    if (!Enum.TryParse(flagText.Trim(), ignoreCase: true, out AdvancedRoleFlags flag)
                        || !AdvancedRoleFlagsUtility.IsValid(flag))
                    {
                        throw new CharacterDataValidationException(
                            $"Invalid AdvancedRoleFlags value '{flagText}'.",
                            itemPath,
                            sourceName);
                    }

                    combined |= flag;
                }

                return combined;
            }

            if (raw is JsonNumber num && num.IsInteger)
            {
                if (!int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mask))
                {
                    throw new CharacterDataValidationException(
                        $"Invalid AdvancedRoleFlags integer '{num.Raw}'.",
                        path,
                        sourceName);
                }

                var flags = (AdvancedRoleFlags)mask;
                if (!AdvancedRoleFlagsUtility.IsValid(flags))
                {
                    throw new CharacterDataValidationException(
                        $"Invalid AdvancedRoleFlags bitmask '{mask}'.",
                        path,
                        sourceName);
                }

                return flags;
            }

            throw new CharacterDataValidationException(
                $"Property '{key}' must be a string, string array, integer bitmask, or null.",
                path,
                sourceName);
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

                throw new CharacterDataValidationException($"Invalid RarityTier value '{text}'.", path, sourceName);
            }

            if (raw is JsonNumber num && num.IsInteger
                && int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal))
            {
                RarityTier cast = (RarityTier)intVal;
                if (Enum.IsDefined(typeof(RarityTier), cast))
                {
                    return cast;
                }
            }

            throw new CharacterDataValidationException($"Property '{key}' must be a valid RarityTier string (OneStar/TwoStar/ThreeStar) or integer (1/2/3).", path, sourceName);
        }

        // ==================================================================
        // 内部零依赖确定性 JSON 写入器
        // ==================================================================

        private sealed class JsonWriter
        {
            private readonly StringBuilder _sb = new StringBuilder();
            private readonly Stack<ContainerState> _stack = new Stack<ContainerState>();
            private readonly bool _indented;
            private bool _expectingPropertyValue;

            private sealed class ContainerState
            {
                public readonly bool IsArray;
                public int ItemCount;

                public ContainerState(bool isArray)
                {
                    IsArray = isArray;
                }
            }

            public JsonWriter(bool indented)
            {
                _indented = indented;
            }

            public void BeginObject()
            {
                BeforeValue();
                _sb.Append('{');
                _stack.Push(new ContainerState(isArray: false));
            }

            public void EndObject()
            {
                ContainerState state = _stack.Pop();
                if (state.ItemCount > 0 && _indented)
                {
                    _sb.Append('\n');
                    AppendIndent(_stack.Count);
                }
                _sb.Append('}');
            }

            public void BeginArray()
            {
                BeforeValue();
                _sb.Append('[');
                _stack.Push(new ContainerState(isArray: true));
            }

            public void EndArray()
            {
                ContainerState state = _stack.Pop();
                if (state.ItemCount > 0 && _indented)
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
                _expectingPropertyValue = true;
            }

            public void WriteProperty(string name, string value)
            {
                WritePropertyName(name);
                BeforeValue();
                AppendEscapedString(value ?? string.Empty);
            }

            public void WriteNullableProperty(string name, string value)
            {
                WritePropertyName(name);
                BeforeValue();
                if (value == null)
                {
                    _sb.Append("null");
                }
                else
                {
                    AppendEscapedString(value);
                }
            }

            public void WriteProperty(string name, int value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            }

            public void WriteNullableProperty(string name, int? value)
            {
                WritePropertyName(name);
                BeforeValue();
                if (!value.HasValue)
                {
                    _sb.Append("null");
                }
                else
                {
                    _sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
                }
            }

            public void WriteProperty(string name, double value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value.ToString("G17", CultureInfo.InvariantCulture));
            }

            public void WriteNullableProperty(string name, double? value)
            {
                WritePropertyName(name);
                BeforeValue();
                if (!value.HasValue)
                {
                    _sb.Append("null");
                }
                else
                {
                    _sb.Append(value.Value.ToString("G17", CultureInfo.InvariantCulture));
                }
            }

            public void WriteProperty(string name, bool value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value ? "true" : "false");
            }

            public void WriteStringValue(string value)
            {
                BeforeValue();
                AppendEscapedString(value ?? string.Empty);
            }

            public override string ToString()
            {
                return _sb.ToString();
            }

            private void BeforeValue()
            {
                if (_expectingPropertyValue)
                {
                    _expectingPropertyValue = false;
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
                                _sb.Append("\\u");
                                _sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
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

        // ==================================================================
        // 内部零依赖严格 JSON 解析器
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
                    throw new CharacterDataValidationException(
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
                    throw new CharacterDataValidationException("Unexpected end of JSON input.", "$", _sourceName);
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

                        throw new CharacterDataValidationException(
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
                        throw new CharacterDataValidationException(
                            $"Expected property name string at position {_pos}.",
                            "$",
                            _sourceName);
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':')
                    {
                        throw new CharacterDataValidationException(
                            $"Expected ':' after property '{key}' at position {_pos}.",
                            key,
                            _sourceName);
                    }

                    _pos++; // ':'
                    object value = ParseValue();
                    if (dict.ContainsKey(key))
                    {
                        throw new CharacterDataValidationException($"Duplicate JSON property '{key}'.", key, _sourceName);
                    }

                    dict[key] = value;
                    SkipWhitespace();

                    if (_pos >= _text.Length)
                    {
                        throw new CharacterDataValidationException("Unterminated JSON object.", "$", _sourceName);
                    }

                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new CharacterDataValidationException(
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
                        throw new CharacterDataValidationException("Unterminated JSON array.", "$", _sourceName);
                    }

                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new CharacterDataValidationException(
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
                        throw new CharacterDataValidationException(
                            $"Unescaped control character in string at position {_pos - 1}.",
                            "$",
                            _sourceName);
                    }

                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new CharacterDataValidationException("Unterminated escape sequence in string.", "$", _sourceName);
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
                                    throw new CharacterDataValidationException("Incomplete unicode escape sequence.", "$", _sourceName);
                                }

                                string hex = _text.Substring(_pos, 4);
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                {
                                    throw new CharacterDataValidationException($"Invalid unicode escape '\\u{hex}'.", "$", _sourceName);
                                }

                                sb.Append((char)codeUnit);
                                _pos += 4;
                                break;
                            default:
                                throw new CharacterDataValidationException($"Invalid escape character '\\{esc}'.", "$", _sourceName);
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                throw new CharacterDataValidationException("Unterminated JSON string.", "$", _sourceName);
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
                    throw new CharacterDataValidationException($"Invalid number at position {start}.", "$", _sourceName);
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
                        throw new CharacterDataValidationException($"Invalid fractional number at position {start}.", "$", _sourceName);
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
                        throw new CharacterDataValidationException($"Invalid exponent in number at position {start}.", "$", _sourceName);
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
                    throw new CharacterDataValidationException($"Expected literal '{literal}' at position {_pos}.", "$", _sourceName);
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
