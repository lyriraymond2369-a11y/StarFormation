using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StarGrid.Core.Serialization
{
    /// <summary>
    /// 纯 C# 零依赖 JSON 读取与字段解析异常，附带来源名（文件名）与字段路径。
    /// 各领域加载器可按需捕获并包装为各自的领域校验异常。
    /// </summary>
    public sealed class JsonReadException : Exception
    {
        public string SourceName { get; }
        public string FieldPath { get; }
        public string RawMessage { get; }

        public JsonReadException(string message, string fieldPath = "$", string sourceName = null)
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
    /// JSON 数值原始文本与整型标记快照，避免过早丢失整型/浮点区分。
    /// </summary>
    public readonly struct JsonNumber
    {
        public string Raw { get; }
        public bool IsInteger { get; }

        public JsonNumber(string raw, bool isInteger)
        {
            Raw = raw ?? string.Empty;
            IsInteger = isInteger;
        }

        public override string ToString()
        {
            return Raw;
        }
    }

    /// <summary>
    /// 纯 C#、零外部依赖的严格迷你 JSON 解析器与常用强类型字段读取辅助类
    /// （严格遵守 StarGrid.Core noEngineReferences: true）。
    /// </summary>
    public static class SimpleJsonReader
    {
        /// <summary>将 JSON 文本解析为顶层对象字典；非对象或语法错误时抛出 <see cref="JsonReadException"/>。</summary>
        public static Dictionary<string, object> ParseObject(string json, string sourceName = null)
        {
            object root = ParseValue(json, sourceName);
            return RequireObject(root, "$", sourceName);
        }

        /// <summary>将 JSON 文本解析为任意 JSON 值（Dictionary/List/string/bool/JsonNumber/null）。</summary>
        public static object ParseValue(string json, string sourceName = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new JsonReadException("JSON content cannot be null or whitespace.", "$", sourceName);
            }

            var parser = new JsonParser(json, sourceName);
            return parser.ParseRoot();
        }

        /// <summary>拼接字段路径（如 "$" + "roomId" -> "roomId"；"combat" + "rules" -> "combat.rules"）。</summary>
        public static string JoinPath(string prefix, string field)
        {
            if (string.IsNullOrEmpty(prefix) || prefix == "$")
            {
                return field;
            }

            return $"{prefix}.{field}";
        }

        /// <summary>断言原始值为 JSON 对象字典。</summary>
        public static Dictionary<string, object> RequireObject(object raw, string path, string sourceName = null)
        {
            if (raw is Dictionary<string, object> dict)
            {
                return dict;
            }

            throw new JsonReadException($"Expected JSON object at '{path}'.", path, sourceName);
        }

        /// <summary>读取必填 JSON 对象字段。</summary>
        public static Dictionary<string, object> RequireObject(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new JsonReadException($"Missing required object property '{key}'.", path, sourceName);
            }

            return RequireObject(raw, path, sourceName);
        }

        /// <summary>读取可选 JSON 对象字段；缺省或为 null 时返回 null。</summary>
        public static Dictionary<string, object> OptionalObject(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            return RequireObject(raw, path, sourceName);
        }

        /// <summary>读取必填 JSON 数组字段。</summary>
        public static List<object> RequireArray(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new JsonReadException($"Missing required array property '{key}'.", path, sourceName);
            }

            if (!(raw is List<object> array))
            {
                throw new JsonReadException($"Property '{key}' must be a JSON array.", path, sourceName);
            }

            return array;
        }

        /// <summary>读取可选 JSON 数组字段；缺省或为 null 时返回 null。</summary>
        public static List<object> OptionalArray(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (!(raw is List<object> array))
            {
                throw new JsonReadException($"Expected JSON array at '{path}'.", path, sourceName);
            }

            return array;
        }

        /// <summary>读取必填非空字符串字段。</summary>
        public static string RequireString(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new JsonReadException($"Missing required string property '{key}'.", path, sourceName);
            }

            if (!(raw is string s))
            {
                throw new JsonReadException($"Property '{key}' must be a string.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(s))
            {
                throw new JsonReadException($"Property '{key}' cannot be empty or whitespace.", path, sourceName);
            }

            return s;
        }

        /// <summary>读取可选字符串字段；缺省或为 null 时返回 <paramref name="defaultValue"/>。</summary>
        public static string OptionalString(
            Dictionary<string, object> obj,
            string key,
            string defaultValue = null,
            string path = "$",
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (raw is string s)
            {
                return s;
            }

            throw new JsonReadException($"Property '{key}' must be a string or null.", path, sourceName);
        }

        /// <summary>读取必填 32 位整型字段。</summary>
        public static int RequireInt(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new JsonReadException($"Missing required integer property '{key}'.", path, sourceName);
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        /// <summary>读取可选 32 位整型字段；缺省或为 null 时返回 <paramref name="defaultValue"/>。</summary>
        public static int OptionalInt(
            Dictionary<string, object> obj,
            string key,
            int defaultValue,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        /// <summary>读取可选可空 32 位整型字段。</summary>
        public static int? OptionalNullableInt(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            return ParseIntValue(raw, key, path, sourceName);
        }

        /// <summary>读取必填有限双精度数值字段。</summary>
        public static double RequireDouble(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                throw new JsonReadException($"Missing required number property '{key}'.", path, sourceName);
            }

            return ParseDoubleValue(raw, key, path, sourceName);
        }

        /// <summary>读取可选有限双精度数值字段；缺省或为 null 时返回 <paramref name="defaultValue"/>。</summary>
        public static double OptionalDouble(
            Dictionary<string, object> obj,
            string key,
            double defaultValue,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            return ParseDoubleValue(raw, key, path, sourceName);
        }

        /// <summary>读取可选可空有限双精度数值字段。</summary>
        public static double? OptionalNullableDouble(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            return ParseDoubleValue(raw, key, path, sourceName);
        }

        /// <summary>读取可选布尔字段；缺省或为 null 时返回 <paramref name="defaultValue"/>。</summary>
        public static bool OptionalBool(
            Dictionary<string, object> obj,
            string key,
            bool defaultValue,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (raw is bool b)
            {
                return b;
            }

            throw new JsonReadException($"Property '{key}' must be a boolean.", path, sourceName);
        }

        /// <summary>读取可选可空布尔字段。</summary>
        public static bool? OptionalNullableBool(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return null;
            }

            if (raw is bool b)
            {
                return b;
            }

            throw new JsonReadException($"Property '{key}' must be a boolean or null.", path, sourceName);
        }

        /// <summary>读取必填枚举字段（区分名称，忽略大小写，验证枚举已定义）。</summary>
        public static TEnum RequireEnum<TEnum>(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
            where TEnum : struct
        {
            string raw = RequireString(obj, key, path, sourceName);
            if (!Enum.TryParse(raw.Trim(), ignoreCase: true, out TEnum parsed)
                || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new JsonReadException($"Invalid {typeof(TEnum).Name} value '{raw}'.", path, sourceName);
            }

            return parsed;
        }

        /// <summary>读取可选枚举字段；缺省、null 或空白时返回 <paramref name="defaultValue"/>。</summary>
        public static TEnum OptionalEnum<TEnum>(
            Dictionary<string, object> obj,
            string key,
            TEnum defaultValue,
            string path,
            string sourceName = null)
            where TEnum : struct
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null)
            {
                return defaultValue;
            }

            if (!(raw is string text))
            {
                throw new JsonReadException($"Property '{key}' must be a string or null.", path, sourceName);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return defaultValue;
            }

            if (!Enum.TryParse(text.Trim(), ignoreCase: true, out TEnum parsed)
                || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new JsonReadException($"Invalid {typeof(TEnum).Name} value '{text}'.", path, sourceName);
            }

            return parsed;
        }

        /// <summary>读取可选非空字符串列表字段（缺省或 null 返回空列表，元素自动 Trim 且不允许空白）。</summary>
        public static IReadOnlyList<string> OptionalStringList(
            Dictionary<string, object> obj,
            string key,
            string path,
            string sourceName = null)
        {
            List<object> array = OptionalArray(obj, key, path, sourceName);
            if (array == null || array.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new string[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                string itemPath = $"{path}[{i}]";
                if (!(array[i] is string s) || string.IsNullOrWhiteSpace(s))
                {
                    throw new JsonReadException($"Expected non-empty string at '{itemPath}'.", itemPath, sourceName);
                }

                list[i] = s.Trim();
            }

            return Array.AsReadOnly(list);
        }

        /// <summary>将已解析的 JSON 值转换为紧凑字符串（用于扩展参数透传与日志输出）。</summary>
        public static string StringifyValue(object value)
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

                    sb.Append(StringifyValue(list[i]));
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
                    sb.Append(kv.Key).Append(':').Append(StringifyValue(kv.Value));
                }

                sb.Append('}');
                return sb.ToString();
            }

            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static int ParseIntValue(object raw, string key, string path, string sourceName)
        {
            if (!(raw is JsonNumber num) || !num.IsInteger)
            {
                throw new JsonReadException($"Property '{key}' must be an integer.", path, sourceName);
            }

            if (!int.TryParse(num.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw new JsonReadException($"Property '{key}' value '{num.Raw}' is out of Int32 range.", path, sourceName);
            }

            return value;
        }

        private static double ParseDoubleValue(object raw, string key, string path, string sourceName)
        {
            if (!(raw is JsonNumber num))
            {
                throw new JsonReadException($"Property '{key}' must be a number.", path, sourceName);
            }

            if (!double.TryParse(num.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value)
                || double.IsInfinity(value))
            {
                throw new JsonReadException($"Property '{key}' value '{num.Raw}' is not a valid finite number.", path, sourceName);
            }

            return value;
        }

        // ==================================================================
        // 内部零依赖严格 JSON 词法/语法解析器
        // ==================================================================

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
                    throw new JsonReadException(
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
                    throw new JsonReadException("Unexpected end of JSON input.", "$", _sourceName);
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

                        throw new JsonReadException(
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
                        throw new JsonReadException(
                            $"Expected property name string at position {_pos}.",
                            "$",
                            _sourceName);
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':')
                    {
                        throw new JsonReadException(
                            $"Expected ':' after property '{key}' at position {_pos}.",
                            key,
                            _sourceName);
                    }

                    _pos++; // ':'
                    object value = ParseValue();
                    if (dict.ContainsKey(key))
                    {
                        throw new JsonReadException($"Duplicate JSON property '{key}'.", key, _sourceName);
                    }

                    dict[key] = value;
                    SkipWhitespace();

                    if (_pos >= _text.Length)
                    {
                        throw new JsonReadException("Unterminated JSON object.", "$", _sourceName);
                    }

                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new JsonReadException(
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
                        throw new JsonReadException("Unterminated JSON array.", "$", _sourceName);
                    }

                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }

                    if (_text[_pos] != ',')
                    {
                        throw new JsonReadException(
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
                        throw new JsonReadException(
                            $"Unescaped control character in string at position {_pos - 1}.",
                            "$",
                            _sourceName);
                    }

                    if (c == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new JsonReadException("Unterminated escape sequence in string.", "$", _sourceName);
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
                                    throw new JsonReadException("Incomplete unicode escape sequence.", "$", _sourceName);
                                }

                                string hex = _text.Substring(_pos, 4);
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                {
                                    throw new JsonReadException($"Invalid unicode escape '\\u{hex}'.", "$", _sourceName);
                                }

                                sb.Append((char)codeUnit);
                                _pos += 4;
                                break;
                            default:
                                throw new JsonReadException($"Invalid escape character '\\{esc}'.", "$", _sourceName);
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                throw new JsonReadException("Unterminated JSON string.", "$", _sourceName);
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
                    throw new JsonReadException($"Invalid number at position {start}.", "$", _sourceName);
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
                        throw new JsonReadException($"Invalid fractional number at position {start}.", "$", _sourceName);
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
                        throw new JsonReadException($"Invalid exponent in number at position {start}.", "$", _sourceName);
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
                    throw new JsonReadException($"Expected literal '{literal}' at position {_pos}.", "$", _sourceName);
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
