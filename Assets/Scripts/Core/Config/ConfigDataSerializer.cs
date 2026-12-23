using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using StarGrid.Core.Buff;

namespace StarGrid.Core.Config
{
    /// <summary>
    /// 纯 C#、零外部依赖的配置数据 JSON 序列化与严格加载器（严格遵守 StarGrid.Core noEngineReferences: true）。
    /// </summary>
    public static class ConfigDataSerializer
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>将只读配置快照序列化为确定性 JSON 字符串。</summary>
        public static string ToJson(ConfigDataDto config, bool indented = true)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var writer = new JsonWriter(indented);
            writer.BeginObject();
            writer.WriteProperty("schemaVersion", config.SchemaVersion);

            writer.WritePropertyName("gridRules");
            WriteGridRules(writer, config.GridRules);

            writer.WritePropertyName("stages");
            writer.BeginArray();
            for (int i = 0; i < config.Stages.Count; i++)
            {
                WriteStage(writer, config.Stages[i]);
            }
            writer.EndArray();

            writer.WritePropertyName("bossPhase");
            WriteBossPhase(writer, config.BossPhase);

            writer.WritePropertyName("buffs");
            writer.BeginArray();
            for (int i = 0; i < config.Buffs.Count; i++)
            {
                WriteBuff(writer, config.Buffs[i]);
            }
            writer.EndArray();

            writer.EndObject();
            return writer.ToString();
        }

        /// <summary>从 JSON 字符串严格反序列化并校验配置快照，非法配置一律抛出 <see cref="ConfigValidationException"/>。</summary>
        public static ConfigDataDto FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ConfigValidationException("Config JSON cannot be null or whitespace.", "$");
            }

            var parser = new JsonParser(json);
            object rootObj = parser.ParseRoot();
            Dictionary<string, object> root = RequireObject(rootObj, "$");

            int schemaVersion = RequireInt(root, "schemaVersion", "schemaVersion");
            GridRuleConfigDto gridRules = ParseGridRules(RequireObjectProperty(root, "gridRules", "gridRules"));
            IReadOnlyList<StageWaveConfigDto> stages = ParseStages(RequireArrayProperty(root, "stages", "stages"));
            BossPhaseConfigDto bossPhase = ParseBossPhase(RequireObjectProperty(root, "bossPhase", "bossPhase"));
            IReadOnlyList<BuffConfigDto> buffs = ParseBuffs(RequireArrayProperty(root, "buffs", "buffs"));

            return new ConfigDataDto(schemaVersion, gridRules, stages, bossPhase, buffs);
        }

        /// <summary>非抛异常版本的 JSON 加载器。</summary>
        public static bool TryFromJson(string json, out ConfigDataDto config, out string error)
        {
            try
            {
                config = FromJson(json);
                error = string.Empty;
                return true;
            }
            catch (ConfigValidationException ex)
            {
                config = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>导出配置快照到指定 UTF-8 JSON 文件。</summary>
        public static void ExportToFile(ConfigDataDto config, string filePath, bool indented = true)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("FilePath cannot be null or whitespace.", nameof(filePath));
            }

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = ToJson(config, indented);
            File.WriteAllText(filePath, json, Utf8NoBom);
        }

        /// <summary>从指定 UTF-8 JSON 文件加载并校验配置快照。</summary>
        public static ConfigDataDto LoadFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ConfigValidationException("FilePath cannot be null or whitespace.", "filePath");
            }

            if (!File.Exists(filePath))
            {
                throw new ConfigValidationException($"Config file not found: '{filePath}'.", "filePath");
            }

            string json = File.ReadAllText(filePath, Utf8NoBom);
            return FromJson(json);
        }

        // ==================================================================
        // JSON 写入映射
        // ==================================================================

        private static void WriteGridRules(JsonWriter writer, GridRuleConfigDto rules)
        {
            writer.BeginObject();
            writer.WriteProperty("rows", rules.Rows);
            writer.WriteProperty("cols", rules.Cols);
            writer.WriteProperty("maxDeployedUnits", rules.MaxDeployedUnits);
            writer.WriteProperty("totalStages", rules.TotalStages);
            writer.WriteProperty("maxRounds", rules.MaxRounds);
            writer.EndObject();
        }

        private static void WriteStage(JsonWriter writer, StageWaveConfigDto stage)
        {
            writer.BeginObject();
            writer.WriteProperty("stageIndex", stage.StageIndex);
            writer.WriteProperty("stageName", stage.StageName);
            writer.WriteProperty("description", stage.Description);
            writer.WritePropertyName("enemies");
            writer.BeginArray();
            for (int i = 0; i < stage.Enemies.Count; i++)
            {
                EnemySpawnConfigDto enemy = stage.Enemies[i];
                writer.BeginObject();
                writer.WriteProperty("unitId", enemy.UnitId);
                writer.WriteProperty("roleType", enemy.RoleType.ToString());
                writer.WriteProperty("slotIndex", enemy.SlotIndex);
                writer.WriteProperty("maxHp", enemy.MaxHp);
                writer.WriteProperty("attack", enemy.Attack);
                writer.WriteProperty("defense", enemy.Defense);
                writer.WriteProperty("speed", enemy.Speed);
                writer.WriteProperty("isBoss", enemy.IsBoss);
                writer.EndObject();
            }
            writer.EndArray();
            writer.EndObject();
        }

        private static void WriteBossPhase(JsonWriter writer, BossPhaseConfigDto boss)
        {
            writer.BeginObject();
            writer.WriteProperty("bossUnitId", boss.BossUnitId);
            writer.WriteProperty("phase1MinHpRatio", boss.Phase1MinHpRatio);
            writer.WriteProperty("phase2MinHpRatio", boss.Phase2MinHpRatio);
            writer.WriteProperty("phase2DodgeOnEvenRounds", boss.Phase2DodgeOnEvenRounds);
            writer.WriteProperty("overloadStacksPerRound", boss.OverloadStacksPerRound);
            writer.WriteProperty("overloadDamageRatioPerStack", boss.OverloadDamageRatioPerStack);
            writer.EndObject();
        }

        private static void WriteBuff(JsonWriter writer, BuffConfigDto buff)
        {
            writer.BeginObject();
            writer.WriteProperty("id", buff.Id);
            writer.WriteProperty("displayName", buff.DisplayName);
            writer.WriteProperty("effectType", buff.EffectType.ToString());
            writer.WriteProperty("value", buff.Value);
            writer.WriteProperty("description", buff.Description);
            writer.WriteProperty("category", buff.Category.ToString());
            writer.WriteProperty("positionScope", buff.PositionScope.ToString());
            writer.WriteProperty("scopeText", buff.ScopeText);
            writer.WriteProperty("maxStacks", buff.MaxStacks);
            writer.WriteProperty("triggerTag", buff.TriggerTag);
            writer.WriteProperty("parameterCap", buff.ParameterCap);
            writer.EndObject();
        }

        // ==================================================================
        // JSON 读取映射与字段校验
        // ==================================================================

        private static GridRuleConfigDto ParseGridRules(Dictionary<string, object> obj)
        {
            int rows = RequireInt(obj, "rows", "gridRules.rows");
            int cols = RequireInt(obj, "cols", "gridRules.cols");
            int maxDeployedUnits = RequireInt(obj, "maxDeployedUnits", "gridRules.maxDeployedUnits");
            int totalStages = RequireInt(obj, "totalStages", "gridRules.totalStages");
            int maxRounds = RequireInt(obj, "maxRounds", "gridRules.maxRounds");
            return new GridRuleConfigDto(rows, cols, maxDeployedUnits, totalStages, maxRounds);
        }

        private static IReadOnlyList<StageWaveConfigDto> ParseStages(List<object> array)
        {
            var stages = new List<StageWaveConfigDto>(array.Count);
            for (int i = 0; i < array.Count; i++)
            {
                string prefix = $"stages[{i}]";
                Dictionary<string, object> obj = RequireObject(array[i], prefix);
                int stageIndex = RequireInt(obj, "stageIndex", $"{prefix}.stageIndex");
                string stageName = RequireString(obj, "stageName", $"{prefix}.stageName");
                string description = OptionalString(obj, "description", $"{prefix}.description");
                List<object> enemyArr = RequireArrayProperty(obj, "enemies", $"{prefix}.enemies");

                var enemies = new List<EnemySpawnConfigDto>(enemyArr.Count);
                for (int j = 0; j < enemyArr.Count; j++)
                {
                    string ePrefix = $"{prefix}.enemies[{j}]";
                    Dictionary<string, object> eObj = RequireObject(enemyArr[j], ePrefix);
                    string unitId = RequireString(eObj, "unitId", $"{ePrefix}.unitId");
                    RoleType roleType = RequireEnum<RoleType>(eObj, "roleType", $"{ePrefix}.roleType");
                    int slotIndex = RequireInt(eObj, "slotIndex", $"{ePrefix}.slotIndex");
                    int maxHp = RequireInt(eObj, "maxHp", $"{ePrefix}.maxHp");
                    int attack = RequireInt(eObj, "attack", $"{ePrefix}.attack");
                    int defense = RequireInt(eObj, "defense", $"{ePrefix}.defense");
                    int speed = RequireInt(eObj, "speed", $"{ePrefix}.speed");
                    bool isBoss = OptionalBool(eObj, "isBoss", false, $"{ePrefix}.isBoss");

                    enemies.Add(new EnemySpawnConfigDto(unitId, roleType, slotIndex, maxHp, attack, defense, speed, isBoss));
                }

                stages.Add(new StageWaveConfigDto(stageIndex, stageName, description, enemies));
            }

            return stages;
        }

        private static BossPhaseConfigDto ParseBossPhase(Dictionary<string, object> obj)
        {
            string bossUnitId = RequireString(obj, "bossUnitId", "bossPhase.bossUnitId");
            double p1 = RequireDouble(obj, "phase1MinHpRatio", "bossPhase.phase1MinHpRatio");
            double p2 = RequireDouble(obj, "phase2MinHpRatio", "bossPhase.phase2MinHpRatio");
            bool dodgeEven = RequireBool(obj, "phase2DodgeOnEvenRounds", "bossPhase.phase2DodgeOnEvenRounds");
            int stacksPerRound = RequireInt(obj, "overloadStacksPerRound", "bossPhase.overloadStacksPerRound");
            double damageRatio = RequireDouble(obj, "overloadDamageRatioPerStack", "bossPhase.overloadDamageRatioPerStack");

            return new BossPhaseConfigDto(bossUnitId, p1, p2, dodgeEven, stacksPerRound, damageRatio);
        }

        private static IReadOnlyList<BuffConfigDto> ParseBuffs(List<object> array)
        {
            var buffs = new List<BuffConfigDto>(array.Count);
            for (int i = 0; i < array.Count; i++)
            {
                string prefix = $"buffs[{i}]";
                Dictionary<string, object> obj = RequireObject(array[i], prefix);
                string id = RequireString(obj, "id", $"{prefix}.id");
                string displayName = RequireString(obj, "displayName", $"{prefix}.displayName");
                BuffEffectType effectType = RequireEnum<BuffEffectType>(obj, "effectType", $"{prefix}.effectType");
                double value = RequireDouble(obj, "value", $"{prefix}.value");
                string description = OptionalString(obj, "description", $"{prefix}.description");
                BuffCategory category = RequireEnum<BuffCategory>(obj, "category", $"{prefix}.category");
                BuffPositionScope positionScope = RequireEnum<BuffPositionScope>(obj, "positionScope", $"{prefix}.positionScope");
                string scopeText = RequireString(obj, "scopeText", $"{prefix}.scopeText");
                int maxStacks = RequireInt(obj, "maxStacks", $"{prefix}.maxStacks");
                string triggerTag = OptionalString(obj, "triggerTag", $"{prefix}.triggerTag");
                int parameterCap = OptionalInt(obj, "parameterCap", 0, $"{prefix}.parameterCap");

                buffs.Add(new BuffConfigDto(
                    id,
                    displayName,
                    effectType,
                    value,
                    description,
                    category,
                    positionScope,
                    scopeText,
                    maxStacks,
                    triggerTag,
                    parameterCap));
            }

            return buffs;
        }

        private static Dictionary<string, object> RequireObject(object value, string path)
        {
            if (value is Dictionary<string, object> dict)
            {
                return dict;
            }

            throw new ConfigValidationException("Expected a JSON object.", path);
        }

        private static Dictionary<string, object> RequireObjectProperty(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required object property '{key}'.", path);
            }

            return RequireObject(value, path);
        }

        private static List<object> RequireArrayProperty(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required array property '{key}'.", path);
            }

            if (value is List<object> list)
            {
                return list;
            }

            throw new ConfigValidationException($"Expected a JSON array for '{key}'.", path);
        }

        private static string RequireString(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required string property '{key}'.", path);
            }

            if (value is string str)
            {
                return str;
            }

            throw new ConfigValidationException($"Expected a string for '{key}'.", path);
        }

        private static string OptionalString(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value) || value == null)
            {
                return string.Empty;
            }

            if (value is string str)
            {
                return str;
            }

            throw new ConfigValidationException($"Expected a string for '{key}'.", path);
        }

        private static bool RequireBool(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required boolean property '{key}'.", path);
            }

            if (value is bool b)
            {
                return b;
            }

            throw new ConfigValidationException($"Expected a boolean for '{key}'.", path);
        }

        private static bool OptionalBool(Dictionary<string, object> parent, string key, bool defaultValue, string path)
        {
            if (!parent.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            if (value is bool b)
            {
                return b;
            }

            throw new ConfigValidationException($"Expected a boolean for '{key}'.", path);
        }

        private static int RequireInt(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required integer property '{key}'.", path);
            }

            return ConvertToInt(value, key, path);
        }

        private static int OptionalInt(Dictionary<string, object> parent, string key, int defaultValue, string path)
        {
            if (!parent.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            return ConvertToInt(value, key, path);
        }

        private static int ConvertToInt(object value, string key, string path)
        {
            if (value is JsonNumber num)
            {
                if (!num.IsInteger)
                {
                    throw new ConfigValidationException($"Expected an integer for '{key}', got floating-point '{num.Raw}'.", path);
                }

                if (!int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    throw new ConfigValidationException($"Integer value '{num.Raw}' for '{key}' is out of Int32 range.", path);
                }

                return parsed;
            }

            throw new ConfigValidationException($"Expected an integer for '{key}'.", path);
        }

        private static double RequireDouble(Dictionary<string, object> parent, string key, string path)
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required number property '{key}'.", path);
            }

            if (value is JsonNumber num)
            {
                if (!double.TryParse(num.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                    || double.IsNaN(parsed)
                    || double.IsInfinity(parsed))
                {
                    throw new ConfigValidationException($"Invalid finite number '{num.Raw}' for '{key}'.", path);
                }

                return parsed;
            }

            throw new ConfigValidationException($"Expected a number for '{key}'.", path);
        }

        private static TEnum RequireEnum<TEnum>(Dictionary<string, object> parent, string key, string path)
            where TEnum : struct
        {
            if (!parent.TryGetValue(key, out object value))
            {
                throw new ConfigValidationException($"Missing required enum property '{key}'.", path);
            }

            if (value is string str)
            {
                if (string.IsNullOrWhiteSpace(str)
                    || int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    throw new ConfigValidationException($"Invalid enum name '{str}' for '{key}'.", path);
                }

                if (Enum.TryParse(str, ignoreCase: false, out TEnum parsed) && Enum.IsDefined(typeof(TEnum), parsed))
                {
                    return parsed;
                }

                throw new ConfigValidationException($"Unknown {typeof(TEnum).Name} value '{str}' for '{key}'.", path);
            }

            throw new ConfigValidationException($"Expected an enum name string for '{key}'.", path);
        }

        // ==================================================================
        // 内部零依赖 JSON 写入器
        // ==================================================================

        private sealed class JsonWriter
        {
            private readonly StringBuilder _sb = new StringBuilder(2048);
            private readonly bool _indented;
            private readonly Stack<ContainerState> _stack = new Stack<ContainerState>();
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

            public void WriteProperty(string name, int value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            }

            public void WriteProperty(string name, double value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value.ToString("G17", CultureInfo.InvariantCulture));
            }

            public void WriteProperty(string name, bool value)
            {
                WritePropertyName(name);
                BeforeValue();
                _sb.Append(value ? "true" : "false");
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
                        case '"':
                            _sb.Append("\\\"");
                            break;
                        case '\\':
                            _sb.Append("\\\\");
                            break;
                        case '\b':
                            _sb.Append("\\b");
                            break;
                        case '\f':
                            _sb.Append("\\f");
                            break;
                        case '\n':
                            _sb.Append("\\n");
                            break;
                        case '\r':
                            _sb.Append("\\r");
                            break;
                        case '\t':
                            _sb.Append("\\t");
                            break;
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
            private int _pos;

            public JsonParser(string text)
            {
                _text = text;
                _pos = 0;
            }

            public object ParseRoot()
            {
                SkipWhitespace();
                object value = ParseValue();
                SkipWhitespace();
                if (_pos != _text.Length)
                {
                    throw new ConfigValidationException(
                        $"Unexpected trailing token '{_text[_pos]}' at position {_pos}.",
                        "$");
                }

                return value;
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _text.Length)
                {
                    throw new ConfigValidationException("Unexpected end of JSON input.", "$");
                }

                char c = _text[_pos];
                switch (c)
                {
                    case '{':
                        return ParseObject();
                    case '[':
                        return ParseArray();
                    case '"':
                        return ParseString();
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

                        throw new ConfigValidationException(
                            $"Unexpected character '{c}' at position {_pos}.",
                            "$");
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
                        throw new ConfigValidationException($"Expected property name string at position {_pos}.", "$");
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':')
                    {
                        throw new ConfigValidationException($"Expected ':' after property '{key}' at position {_pos}.", "$");
                    }

                    _pos++; // ':'
                    object value = ParseValue();
                    if (dict.ContainsKey(key))
                    {
                        throw new ConfigValidationException($"Duplicate JSON property '{key}'.", key);
                    }

                    dict[key] = value;
                    SkipWhitespace();

                    if (_pos >= _text.Length)
                    {
                        throw new ConfigValidationException("Unterminated JSON object.", "$");
                    }

                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new ConfigValidationException($"Expected ',' or '}}' at position {_pos}.", "$");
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
                        throw new ConfigValidationException("Unterminated JSON array.", "$");
                    }

                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new ConfigValidationException($"Expected ',' or ']' at position {_pos}.", "$");
                    }

                    _pos++; // ','
                }
            }

            private string ParseString()
            {
                _pos++; // opening '"'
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
                        throw new ConfigValidationException($"Unescaped control character in string at position {_pos - 1}.", "$");
                    }

                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new ConfigValidationException("Unterminated escape sequence in string.", "$");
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
                                    throw new ConfigValidationException("Incomplete unicode escape sequence.", "$");
                                }

                                string hex = _text.Substring(_pos, 4);
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                {
                                    throw new ConfigValidationException($"Invalid unicode escape '\\u{hex}'.", "$");
                                }

                                sb.Append((char)codeUnit);
                                _pos += 4;
                                break;
                            default:
                                throw new ConfigValidationException($"Invalid escape character '\\{esc}'.", "$");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                throw new ConfigValidationException("Unterminated JSON string.", "$");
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
                    throw new ConfigValidationException($"Invalid number at position {start}.", "$");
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
                        throw new ConfigValidationException($"Invalid fractional number at position {start}.", "$");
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
                        throw new ConfigValidationException($"Invalid exponent in number at position {start}.", "$");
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
                    throw new ConfigValidationException($"Expected literal '{literal}' at position {_pos}.", "$");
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
