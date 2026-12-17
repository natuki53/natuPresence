using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Natu.Presence
{
    internal sealed class JsonFormatException : Exception
    {
        public JsonFormatException(string message) : base(message) { }
    }

    /// <summary>
    /// 依存パッケージを増やさないための小さな JSON 実装。外部から受け取るデータにも使うため、
    /// 深さを制限し、仕様外の入力を拒否する。値は Dictionary / List / string / long / double / bool / null で表す。
    /// </summary>
    internal static class Json
    {
        private const int MaxDepth = 32;

        public static object Parse(string text)
        {
            if (text == null) throw new JsonFormatException("empty input");
            var reader = new Reader(text);
            return reader.ReadDocument();
        }

        public static Dictionary<string, object> ParseObject(string text) =>
            Parse(text) as Dictionary<string, object> ?? throw new JsonFormatException("object expected");

        public static string Serialize(object value, bool indent = false)
        {
            var builder = new StringBuilder();
            Write(builder, value, indent, 0);
            return builder.ToString();
        }

        public static Dictionary<string, object> GetObject(this Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out var value) ? value as Dictionary<string, object> : null;

        public static List<object> GetList(this Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out var value) ? value as List<object> : null;

        public static string GetString(this Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out var value) ? value as string : null;

        public static long? GetLong(this Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out var value) && value is long number ? number : (long?)null;

        private static void Write(StringBuilder builder, object value, bool indent, int depth)
        {
            if (depth > MaxDepth) throw new JsonFormatException("too deep");
            switch (value)
            {
                case null: builder.Append("null"); break;
                case string s: WriteString(builder, s); break;
                case bool b: builder.Append(b ? "true" : "false"); break;
                case int i: builder.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: builder.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d)) throw new JsonFormatException("invalid number");
                    builder.Append(d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case IDictionary<string, object> map:
                    WriteContainer(builder, '{', '}', map, indent, depth, pair =>
                    {
                        WriteString(builder, pair.Key);
                        builder.Append(indent ? ": " : ":");
                        Write(builder, pair.Value, indent, depth + 1);
                    });
                    break;
                case IEnumerable<object> list:
                    WriteContainer(builder, '[', ']', list, indent, depth, item => Write(builder, item, indent, depth + 1));
                    break;
                default: throw new JsonFormatException("unsupported type " + value.GetType().Name);
            }
        }

        private static void WriteContainer<T>(StringBuilder builder, char open, char close, IEnumerable<T> items,
            bool indent, int depth, Action<T> write)
        {
            builder.Append(open);
            var any = false;
            foreach (var item in items)
            {
                if (any) builder.Append(',');
                any = true;
                if (indent) builder.Append('\n').Append(' ', (depth + 1) * 2);
                write(item);
            }
            if (any && indent) builder.Append('\n').Append(' ', depth * 2);
            builder.Append(close);
        }

        private static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < ' ' || c == '\u2028' || c == '\u2029') builder.Append("\\u").Append(((int)c).ToString("x4"));
                        else builder.Append(c);
                        break;
                }
            }
            builder.Append('"');
        }

        private sealed class Reader
        {
            private readonly string _text;
            private int _position;

            public Reader(string text)
            {
                _text = text;
                if (text.Length > 0 && text[0] == '\ufeff') _position = 1;
            }

            public object ReadDocument()
            {
                var value = ReadValue(0);
                SkipSpace();
                if (_position != _text.Length) throw Error("unexpected trailing data");
                return value;
            }

            private object ReadValue(int depth)
            {
                if (depth > MaxDepth) throw Error("too deep");
                SkipSpace();
                if (_position >= _text.Length) throw Error("unexpected end");
                switch (_text[_position])
                {
                    case '{': return ReadObject(depth);
                    case '[': return ReadArray(depth);
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return ReadNumber();
                }
            }

            private Dictionary<string, object> ReadObject(int depth)
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                _position++;
                if (TryConsume('}')) return map;
                while (true)
                {
                    SkipSpace();
                    if (_position >= _text.Length || _text[_position] != '"') throw Error("property name expected");
                    var key = ReadString();
                    if (!TryConsume(':')) throw Error("':' expected");
                    if (map.ContainsKey(key)) throw Error("duplicate property");
                    map[key] = ReadValue(depth + 1);
                    if (TryConsume('}')) return map;
                    if (!TryConsume(',')) throw Error("',' expected");
                }
            }

            private List<object> ReadArray(int depth)
            {
                var list = new List<object>();
                _position++;
                if (TryConsume(']')) return list;
                while (true)
                {
                    list.Add(ReadValue(depth + 1));
                    if (TryConsume(']')) return list;
                    if (!TryConsume(',')) throw Error("',' expected");
                }
            }

            private string ReadString()
            {
                _position++;
                var builder = new StringBuilder();
                while (true)
                {
                    if (_position >= _text.Length) throw Error("unterminated string");
                    var c = _text[_position++];
                    if (c == '"') return builder.ToString();
                    if (c < ' ') throw Error("control character in string");
                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }
                    if (_position >= _text.Length) throw Error("unterminated escape");
                    c = _text[_position++];
                    switch (c)
                    {
                        case '"': case '\\': case '/': builder.Append(c); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            if (_position + 4 > _text.Length ||
                                !ushort.TryParse(_text.Substring(_position, 4), NumberStyles.AllowHexSpecifier,
                                    CultureInfo.InvariantCulture, out var code)) throw Error("invalid unicode escape");
                            builder.Append((char)code);
                            _position += 4;
                            break;
                        default: throw Error("invalid escape");
                    }
                }
            }

            private object ReadNumber()
            {
                var start = _position;
                if (Peek('-')) _position++;
                var integerStart = _position;
                SkipDigits();
                if (_position == integerStart) throw Error("value expected");
                if (_text[integerStart] == '0' && _position - integerStart > 1) throw Error("leading zero");
                var isInteger = true;
                if (Peek('.'))
                {
                    isInteger = false;
                    _position++;
                    var from = _position;
                    SkipDigits();
                    if (_position == from) throw Error("invalid number");
                }
                if (Peek('e') || Peek('E'))
                {
                    isInteger = false;
                    _position++;
                    if (Peek('+') || Peek('-')) _position++;
                    var from = _position;
                    SkipDigits();
                    if (_position == from) throw Error("invalid number");
                }
                var token = _text.Substring(start, _position - start);
                if (isInteger && long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                    return integer;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                    !double.IsInfinity(number)) return number;
                throw Error("invalid number");
            }

            private void SkipDigits()
            {
                while (_position < _text.Length && _text[_position] >= '0' && _text[_position] <= '9') _position++;
            }

            private bool Peek(char c) => _position < _text.Length && _text[_position] == c;

            private bool TryConsume(char c)
            {
                SkipSpace();
                if (!Peek(c)) return false;
                _position++;
                return true;
            }

            private void Expect(string token)
            {
                if (string.CompareOrdinal(_text, _position, token, 0, token.Length) != 0) throw Error("value expected");
                _position += token.Length;
            }

            private void SkipSpace()
            {
                while (_position < _text.Length)
                {
                    var c = _text[_position];
                    if (c != ' ' && c != '\t' && c != '\n' && c != '\r') return;
                    _position++;
                }
            }

            private JsonFormatException Error(string message) => new JsonFormatException($"{message} (at {_position})");
        }
    }
}
