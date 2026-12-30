using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace QFS
{
    // Thrown for any malformed input or type-mapping failure — callers already catch this the
    // same way they used to catch Newtonsoft.Json.JsonException.
    internal class JsonException : Exception
    {
        public JsonException(string message) : base(message) { }
        public JsonException(string message, Exception inner) : base(message, inner) { }
    }

    // Minimal JSON reader/writer replacing Newtonsoft.Json for this project's needs: plain DTOs
    // with public instance fields, nested objects, List<T>/T[] collections, Dictionary<string, ?>
    // (used by Telemetry's ad-hoc payloads), and enums written/read as their string name (not
    // their int value) — matching the on-disk format every previously-saved JSON file already
    // uses, so nothing needs migrating.
    internal static class Json
    {
        private const string Indent = "  ";
        private static readonly ConcurrentDictionary<Type, ObjectContract> Contracts = new();

        private sealed class ObjectContract
        {
            private readonly Type _type;
            private readonly FieldContract[] _fields;

            public ObjectContract(Type type)
            {
                _type = type;
                var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
                _fields = new FieldContract[fields.Length];
                for (int i = 0; i < fields.Length; i++) _fields[i] = new FieldContract(fields[i]);
            }

            public void Write(StringBuilder sb, object value, int depth, bool pretty)
            {
                sb.Append('{');
                bool wroteField = false;
                foreach (var field in _fields)
                {
                    var fieldValue = field.GetValue(value);
                    if (fieldValue == null) continue;
                    if (wroteField) sb.Append(',');
                    NewlineIndent(sb, depth + 1, pretty);
                    field.WriteName(sb);
                    sb.Append(pretty ? ": " : ":");
                    WriteValue(sb, fieldValue, depth + 1, pretty);
                    wroteField = true;
                }
                if (wroteField) NewlineIndent(sb, depth, pretty);
                sb.Append('}');
            }

            public object Read(Dictionary<string, object> source)
            {
                var instance = Activator.CreateInstance(_type);
                foreach (var field in _fields) field.Read(source, instance);
                return instance;
            }

            private sealed class FieldContract
            {
                private readonly FieldInfo _field;
                private readonly Type _type;
                private readonly string _name;

                public FieldContract(FieldInfo field)
                {
                    _field = field;
                    _type = field.FieldType;
                    var sb = new StringBuilder();
                    WriteString(sb, field.Name);
                    _name = sb.ToString();
                }

                public object GetValue(object value) => _field.GetValue(value);
                public void WriteName(StringBuilder sb) => sb.Append(_name);

                public void Read(Dictionary<string, object> source, object instance)
                {
                    if (source.TryGetValue(_field.Name, out var raw))
                        _field.SetValue(instance, ConvertTo(raw, _type));
                }
            }
        }

        private static ObjectContract Contract(Type type) => Contracts.GetOrAdd(type, value => new ObjectContract(value));

        // ── PUBLIC API ──────────────────────────────────────────────────────────

        public static string Serialize(object value, bool prettyPrint = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0, prettyPrint);
            return sb.ToString();
        }

        public static T Deserialize<T>(string json) => (T)Deserialize(json, typeof(T));

        public static object Deserialize(string json, Type type)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var parser = new Parser(json);
                var root = parser.ParseValue();
                parser.SkipWhitespace();
                if (!parser.AtEnd)
                    throw new JsonException("Unexpected trailing content after JSON value.");
                return ConvertTo(root, type);
            }
            catch (JsonException) { throw; }
            catch (Exception e)
            {
                throw new JsonException($"Failed to parse JSON: {e.Message}", e);
            }
        }

        // ── WRITE ───────────────────────────────────────────────────────────────

        private static void WriteValue(StringBuilder sb, object value, int depth, bool pretty)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    return;
                case string s:
                    WriteString(sb, s);
                    return;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    return;
                case Enum e:
                    WriteString(sb, e.ToString());
                    return;
                case float f:
                    sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case double d:
                    sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case IFormattable numeric when IsNumeric(value):
                    sb.Append(numeric.ToString(null, CultureInfo.InvariantCulture));
                    return;
                case IDictionary dict:
                    WriteObject(sb, dict, depth, pretty);
                    return;
                case IEnumerable list:
                    WriteArray(sb, list, depth, pretty);
                    return;
                default:
                    WriteReflectedObject(sb, value, depth, pretty);
                    return;
            }
        }

        private static bool IsNumeric(object value) =>
            value is byte or sbyte or short or ushort or int or uint or long or ulong or decimal;

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= ' ' && c != '"' && c != '\\') continue;
                sb.Append(s, start, i - start);
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                        break;
                }
                start = i + 1;
            }
            sb.Append(s, start, s.Length - start);
            sb.Append('"');
        }

        private static void WriteObject(StringBuilder sb, IDictionary dict, int depth, bool pretty)
        {
            var keys = new List<string>();
            foreach (var key in dict.Keys) keys.Add(key.ToString());

            if (keys.Count == 0) { sb.Append("{}"); return; }

            sb.Append('{');
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(',');
                NewlineIndent(sb, depth + 1, pretty);
                WriteString(sb, keys[i]);
                sb.Append(pretty ? ": " : ":");
                // Container values (dictionary entries, array elements) are written as-is,
                // including null — only object *fields* are omitted when null (see below).
                WriteValue(sb, dict[keys[i]], depth + 1, pretty);
            }
            NewlineIndent(sb, depth, pretty);
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable list, int depth, bool pretty)
        {
            var items = list as IList;
            if (list is Array array && (array.Rank != 1 || array.GetLowerBound(0) != 0)) items = null;
            if (items == null)
            {
                var buffered = new List<object>();
                foreach (var item in list) buffered.Add(item);
                items = buffered;
            }

            if (items.Count == 0) { sb.Append("[]"); return; }

            sb.Append('[');
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                NewlineIndent(sb, depth + 1, pretty);
                WriteValue(sb, items[i], depth + 1, pretty);
            }
            NewlineIndent(sb, depth, pretty);
            sb.Append(']');
        }

        // Reflects over public instance fields, matching Newtonsoft's default field/property
        // serialization for this project's plain-field DTOs. A null field is omitted entirely,
        // matching NullValueHandling.Ignore (the setting every call site in this project used).
        private static void WriteReflectedObject(StringBuilder sb, object value, int depth, bool pretty) =>
            Contract(value.GetType()).Write(sb, value, depth, pretty);

        private static void NewlineIndent(StringBuilder sb, int depth, bool pretty)
        {
            if (!pretty) return;
            sb.Append('\n');
            sb.Append(' ', depth * Indent.Length);
        }

        // ── READ / TYPE MAPPING ─────────────────────────────────────────────────

        private static object ConvertTo(object raw, Type type)
        {
            if (type == typeof(object)) return raw;

            var underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null)
                return raw == null ? null : ConvertTo(raw, underlying);

            if (raw == null)
                return type.IsValueType ? Activator.CreateInstance(type) : null;

            if (type == typeof(string)) return (string)raw;
            if (type == typeof(bool)) return (bool)raw;

            if (type.IsEnum)
            {
                var text = raw as string;
                if (string.IsNullOrEmpty(text)) return Activator.CreateInstance(type);
                try { return Enum.Parse(type, text, ignoreCase: true); }
                catch (Exception e) { throw new JsonException($"Unknown enum value '{text}' for {type.Name}.", e); }
            }

            if (IsNumericType(type))
                return Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);

            if (type.IsArray)
            {
                var elementType = type.GetElementType();
                var source = raw as List<object> ?? throw new JsonException($"Expected a JSON array for {type.Name}.");
                var array = Array.CreateInstance(elementType, source.Count);
                for (int i = 0; i < source.Count; i++)
                    array.SetValue(ConvertTo(source[i], elementType), i);
                return array;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var elementType = type.GetGenericArguments()[0];
                var source = raw as List<object> ?? throw new JsonException($"Expected a JSON array for {type.Name}.");
                var list = (IList)Activator.CreateInstance(type);
                foreach (var item in source)
                    list.Add(ConvertTo(item, elementType));
                return list;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var args = type.GetGenericArguments();
                var source = raw as Dictionary<string, object> ?? throw new JsonException($"Expected a JSON object for {type.Name}.");
                var dict = (IDictionary)Activator.CreateInstance(type);
                foreach (var kvp in source)
                    dict.Add(ConvertTo(kvp.Key, args[0]), ConvertTo(kvp.Value, args[1]));
                return dict;
            }

            // Plain object: reflect over the source dictionary's keys onto the target's fields.
            {
                var source = raw as Dictionary<string, object> ?? throw new JsonException($"Expected a JSON object for {type.Name}.");
                return Contract(type).Read(source);
            }
        }

        private static bool IsNumericType(Type type) =>
            type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
            type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong) ||
            type == typeof(float) || type == typeof(double) || type == typeof(decimal);

        // ── PARSER ──────────────────────────────────────────────────────────────

        // Parses into a plain value tree: Dictionary<string, object> / List<object> / string /
        // double / bool / null — later mapped onto the requested type by ConvertTo.
        private class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s) { _s = s; _i = 0; }

            public bool AtEnd => _i >= _s.Length;

            public void SkipWhitespace()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            private char Current => _i < _s.Length ? _s[_i] : throw new JsonException("Unexpected end of JSON input.");

            public object ParseValue()
            {
                SkipWhitespace();
                switch (Current)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return ParseNumber();
                }
            }

            private void Expect(string literal)
            {
                if (_i + literal.Length > _s.Length || string.CompareOrdinal(_s, _i, literal, 0, literal.Length) != 0)
                    throw new JsonException($"Expected literal '{literal}' at position {_i}.");
                _i += literal.Length;
            }

            private Dictionary<string, object> ParseObject()
            {
                var obj = new Dictionary<string, object>();
                _i++; // {
                SkipWhitespace();
                if (Current == '}') { _i++; return obj; }

                while (true)
                {
                    SkipWhitespace();
                    var key = ParseString();
                    SkipWhitespace();
                    if (Current != ':') throw new JsonException($"Expected ':' at position {_i}.");
                    _i++;
                    obj[key] = ParseValue();
                    SkipWhitespace();
                    if (Current == ',') { _i++; continue; }
                    if (Current == '}') { _i++; break; }
                    throw new JsonException($"Expected ',' or '}}' at position {_i}.");
                }
                return obj;
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _i++; // [
                SkipWhitespace();
                if (Current == ']') { _i++; return list; }

                while (true)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (Current == ',') { _i++; continue; }
                    if (Current == ']') { _i++; break; }
                    throw new JsonException($"Expected ',' or ']' at position {_i}.");
                }
                return list;
            }

            private string ParseString()
            {
                if (Current != '"') throw new JsonException($"Expected '\"' at position {_i}.");
                _i++;
                int start = _i;
                StringBuilder sb = null;
                while (true)
                {
                    if (_i >= _s.Length) throw new JsonException("Unterminated string literal.");
                    char c = _s[_i++];
                    if (c == '"')
                    {
                        if (sb == null) return _s.Substring(start, _i - start - 1);
                        sb.Append(_s, start, _i - start - 1);
                        return sb.ToString();
                    }
                    if (c < ' ') throw new JsonException($"Unescaped control character at position {_i - 1}.");
                    if (c == '\\')
                    {
                        sb ??= new StringBuilder();
                        sb.Append(_s, start, _i - start - 1);
                        if (_i >= _s.Length) throw new JsonException("Unterminated escape sequence.");
                        char esc = _s[_i++];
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
                                if (_i + 4 > _s.Length) throw new JsonException("Invalid \\u escape sequence.");
                                var hex = _s.Substring(_i, 4);
                                sb.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                _i += 4;
                                break;
                            default:
                                throw new JsonException($"Invalid escape character '\\{esc}'.");
                        }
                        start = _i;
                    }
                }
            }

            private double ParseNumber()
            {
                int start = _i;
                if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E'
                       || ((_s[_i] == '+' || _s[_i] == '-') && _i > start && (_s[_i - 1] == 'e' || _s[_i - 1] == 'E'))))
                    _i++;
                if (_i == start) throw new JsonException($"Invalid number at position {_i}.");
                var text = _s.Substring(start, _i - start);
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    throw new JsonException($"Invalid number literal '{text}'.");
                return value;
            }
        }
    }
}
