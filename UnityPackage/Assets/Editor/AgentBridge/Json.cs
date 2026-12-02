using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AgentBridge
{
    /// <summary>
    /// Минимальный JSON-парсер/сериализатор. Нужен, чтобы мост принимал произвольные
    /// структурированные аргументы и отдавал произвольные ответы без Newtonsoft.
    /// Объект -> Dictionary&lt;string, object&gt;, массив -> List&lt;object&gt;,
    /// целые -> long, дробные -> double, строки -> string, плюс bool и null.
    /// </summary>
    internal static class Json
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var parser = new Parser(text);
            parser.SkipWhitespace();
            object value = parser.ParseValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd) throw new FormatException("Лишние символы после JSON, позиция " + parser.Position);
            return value;
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder(256);
            Write(sb, value);
            return sb.ToString();
        }

        // ---------- хелперы доступа ----------

        public static Dictionary<string, object> AsDict(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> AsList(object value)
        {
            return value as List<object>;
        }

        public static object Get(Dictionary<string, object> dict, string key)
        {
            if (dict == null) return null;
            object value;
            return dict.TryGetValue(key, out value) ? value : null;
        }

        public static bool Has(Dictionary<string, object> dict, string key)
        {
            return dict != null && dict.ContainsKey(key) && dict[key] != null;
        }

        public static string Str(Dictionary<string, object> dict, string key, string fallback = null)
        {
            object value = Get(dict, key);
            if (value == null) return fallback;
            if (value is string s) return s;
            return Convert.ToString(value, Inv);
        }

        public static double Num(Dictionary<string, object> dict, string key, double fallback = 0)
        {
            object value = Get(dict, key);
            if (value == null) return fallback;
            return ToNumber(value, fallback);
        }

        public static int Int(Dictionary<string, object> dict, string key, int fallback = 0)
        {
            return (int)Math.Round(Num(dict, key, fallback));
        }

        public static bool Bool(Dictionary<string, object> dict, string key, bool fallback = false)
        {
            object value = Get(dict, key);
            if (value == null) return fallback;
            if (value is bool b) return b;
            if (value is string s)
            {
                if (s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
                if (s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            }
            double d;
            if (value is long || value is double) { d = ToNumber(value, fallback ? 1 : 0); return d != 0; }
            return fallback;
        }

        public static double ToNumber(object value, double fallback = 0)
        {
            if (value == null) return fallback;
            if (value is double d) return d;
            if (value is long l) return l;
            if (value is int i) return i;
            if (value is float f) return f;
            if (value is bool b) return b ? 1 : 0;
            if (value is string s)
            {
                double parsed;
                if (double.TryParse(s, NumberStyles.Float, Inv, out parsed)) return parsed;
            }
            return fallback;
        }

        /// <summary>Достаёт список чисел из массива JSON или из {"x":..,"y":..,"z":..}.</summary>
        public static List<double> Numbers(object value)
        {
            var result = new List<double>();
            if (value == null) return result;
            var list = AsList(value);
            if (list != null)
            {
                foreach (object item in list) result.Add(ToNumber(item));
                return result;
            }
            var dict = AsDict(value);
            if (dict != null)
            {
                string[] keys = { "x", "y", "z", "w" };
                foreach (string k in keys)
                {
                    if (dict.ContainsKey(k)) result.Add(ToNumber(dict[k]));
                }
            }
            return result;
        }

        // ---------- запись ----------

        private static void Write(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }

            if (value is string s) { WriteString(sb, s); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is long l) { sb.Append(l.ToString(Inv)); return; }
            if (value is int i) { sb.Append(i.ToString(Inv)); return; }
            if (value is short sh) { sb.Append(sh.ToString(Inv)); return; }
            if (value is byte by) { sb.Append(by.ToString(Inv)); return; }
            if (value is float f) { WriteDouble(sb, f); return; }
            if (value is double d) { WriteDouble(sb, d); return; }
            if (value is decimal m) { sb.Append(m.ToString(Inv)); return; }
            if (value is char ch) { WriteString(sb, ch.ToString()); return; }

            var dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var pair in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, pair.Key);
                    sb.Append(':');
                    Write(sb, pair.Value);
                }
                sb.Append('}');
                return;
            }

            var idict = value as IDictionary;
            if (idict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in idict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(entry.Key, Inv));
                    sb.Append(':');
                    Write(sb, entry.Value);
                }
                sb.Append('}');
                return;
            }

            var enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in enumerable)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item);
                }
                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(value, Inv));
        }

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            // Целые значения отдаём без ".0", чтобы клиенту было приятнее.
            if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15)
            {
                sb.Append(((long)Math.Round(d)).ToString(Inv));
                return;
            }
            sb.Append(d.ToString("R", Inv));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", Inv));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------- разбор ----------

        private sealed class Parser
        {
            private readonly string _text;
            private int _index;

            public Parser(string text)
            {
                _text = text;
                _index = 0;
            }

            public int Position { get { return _index; } }

            public bool AtEnd { get { return _index >= _text.Length; } }

            private char Peek
            {
                get { return _index < _text.Length ? _text[_index] : '\0'; }
            }

            public void SkipWhitespace()
            {
                while (_index < _text.Length)
                {
                    char c = _text[_index];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') _index++;
                    else break;
                }
            }

            private void Expect(char c)
            {
                if (AtEnd || _text[_index] != c)
                {
                    throw new FormatException("Ожидался '" + c + "' на позиции " + _index);
                }
                _index++;
            }

            public object ParseValue()
            {
                if (AtEnd) throw new FormatException("Неожиданный конец JSON");
                char c = _text[_index];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': ExpectWord("true"); return true;
                    case 'f': ExpectWord("false"); return false;
                    case 'n': ExpectWord("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw new FormatException("Неожиданный символ '" + c + "' на позиции " + _index);
                }
            }

            private void ExpectWord(string word)
            {
                if (_index + word.Length > _text.Length ||
                    string.CompareOrdinal(_text, _index, word, 0, word.Length) != 0)
                {
                    throw new FormatException("Ожидалось '" + word + "' на позиции " + _index);
                }
                _index += word.Length;
            }

            private Dictionary<string, object> ParseObject()
            {
                var result = new Dictionary<string, object>();
                Expect('{');
                SkipWhitespace();
                if (!AtEnd && Peek == '}') { _index++; return result; }
                while (true)
                {
                    SkipWhitespace();
                    string key = ParseString();
                    SkipWhitespace();
                    Expect(':');
                    SkipWhitespace();
                    result[key] = ParseValue();
                    SkipWhitespace();
                    if (AtEnd) throw new FormatException("Незакрытый объект JSON");
                    if (Peek == ',') { _index++; continue; }
                    Expect('}');
                    return result;
                }
            }

            private List<object> ParseArray()
            {
                var result = new List<object>();
                Expect('[');
                SkipWhitespace();
                if (!AtEnd && Peek == ']') { _index++; return result; }
                while (true)
                {
                    SkipWhitespace();
                    result.Add(ParseValue());
                    SkipWhitespace();
                    if (AtEnd) throw new FormatException("Незакрытый массив JSON");
                    if (Peek == ',') { _index++; continue; }
                    Expect(']');
                    return result;
                }
            }

            private string ParseString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw new FormatException("Незакрытая строка JSON");
                    char c = _text[_index++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }

                    if (AtEnd) throw new FormatException("Незакрытый escape в JSON");
                    char esc = _text[_index++];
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
                            if (_index + 4 > _text.Length) throw new FormatException("Обрезанный \\u escape");
                            string hex = _text.Substring(_index, 4);
                            _index += 4;
                            sb.Append((char)int.Parse(hex, NumberStyles.HexNumber, Inv));
                            break;
                        default:
                            throw new FormatException("Неизвестный escape \\" + esc);
                    }
                }
            }

            private object ParseNumber()
            {
                int start = _index;
                if (Peek == '-') _index++;
                while (!AtEnd && char.IsDigit(_text[_index])) _index++;
                bool isFloat = false;
                if (!AtEnd && _text[_index] == '.')
                {
                    isFloat = true;
                    _index++;
                    while (!AtEnd && char.IsDigit(_text[_index])) _index++;
                }
                if (!AtEnd && (_text[_index] == 'e' || _text[_index] == 'E'))
                {
                    isFloat = true;
                    _index++;
                    if (!AtEnd && (_text[_index] == '+' || _text[_index] == '-')) _index++;
                    while (!AtEnd && char.IsDigit(_text[_index])) _index++;
                }

                string token = _text.Substring(start, _index - start);
                if (token.Length == 0 || token == "-") throw new FormatException("Пустое число на позиции " + start);

                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(token, NumberStyles.Integer, Inv, out l)) return l;
                }
                return double.Parse(token, NumberStyles.Float, Inv);
            }
        }
    }
}
