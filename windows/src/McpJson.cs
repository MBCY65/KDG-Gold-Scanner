// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KdgNetScanner
{
    internal sealed class McpObject : Dictionary<string, object>
    {
        public McpObject(params object[] pairs)
        {
            for (int i = 0; i < pairs.Length; i += 2) Add((string)pairs[i], pairs[i + 1]);
        }
        public object Get(string key) { object v; return TryGetValue(key, out v) ? v : null; }
        public string Str(string key) { return Get(key) as string; }
        public McpObject Obj(string key) { return Get(key) as McpObject; }
    }

    // JSON без привязки полей к классам программы. Размеры на проводе - в байтах UTF-8.
    internal sealed class McpJson
    {
        public const int Request = 32768, Reply = 524288;
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        const int Depth = 24;
        readonly string s;
        int pos;
        McpJson(string text) { s = text; }

        public static object Parse(string text, int limit = Request)
        {
            if (text == null || text.Length > limit) throw new FormatException();
            var reader = new McpJson(text);
            object v = reader.Value(0);
            reader.Space();
            if (reader.pos != text.Length) throw new FormatException();
            return v;
        }

        char Peek { get { return pos == s.Length ? '\0' : s[pos]; } }
        bool Eat(char c) { if (Peek != c) return false; pos++; return true; }
        void Need(char c) { if (!Eat(c)) throw new FormatException(); }
        void Space() { while (Eat(' ') || Eat('\n') || Eat('\r') || Eat('\t')) { } }

        object Value(int depth)
        {
            Space();
            if (depth >= Depth && (Peek == '[' || Peek == '{')) throw new FormatException();
            if (Eat('{'))
            {
                var obj = new McpObject();
                Space();
                if (Eat('}')) return obj;
                do
                {
                    Space();
                    string key = Quoted();
                    if (obj.ContainsKey(key)) throw new FormatException();
                    Space(); Need(':');
                    obj.Add(key, Value(depth + 1));
                    Space();
                } while (Eat(','));
                Need('}'); return obj;
            }
            if (Eat('['))
            {
                var list = new List<object>();
                Space();
                if (Eat(']')) return list;
                do { list.Add(Value(depth + 1)); Space(); } while (Eat(','));
                Need(']'); return list;
            }
            if (Peek == '"') return Quoted();
            if (Eat('t')) { Need('r'); Need('u'); Need('e'); return true; }
            if (Eat('f')) { Need('a'); Need('l'); Need('s'); Need('e'); return false; }
            if (Eat('n')) { Need('u'); Need('l'); Need('l'); return null; }
            return Number();
        }

        void Digits()
        {
            int at = pos;
            while (Peek >= '0' && Peek <= '9') pos++;
            if (at == pos) throw new FormatException();
        }

        object Number()
        {
            int at = pos;
            Eat('-');
            if (!Eat('0')) Digits();
            bool real = Eat('.');
            if (real) Digits();
            if (Eat('e') || Eat('E')) { real = true; if (!Eat('+')) Eat('-'); Digits(); }
            if (pos - at > 64) throw new FormatException();
            string token = s.Substring(at, pos - at);
            long n;
            if (!real && long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return n;
            double x;
            if (!real || !double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                double.IsInfinity(x) || double.IsNaN(x)) throw new FormatException();
            return x;
        }

        static void Validate(string value)
        {
            for (int i = 0; i < value.Length; i++)
                if (char.IsSurrogate(value[i]))
                {
                    if (!char.IsSurrogatePair(value, i)) throw new FormatException();
                    i++;
                }
        }

        string Quoted()
        {
            Need('"');
            var b = new StringBuilder();
            while (!Eat('"'))
            {
                if (Peek < ' ') throw new FormatException();
                if (!Eat('\\')) { b.Append(s[pos++]); continue; }
                if (Eat('u'))
                {
                    int code = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!Uri.IsHexDigit(Peek)) throw new FormatException();
                        code = code * 16 + Uri.FromHex(s[pos++]);
                    }
                    b.Append((char)code);
                }
                else
                {
                    int i = "\"\\/bfnrt".IndexOf(Peek);
                    if (i < 0) throw new FormatException();
                    b.Append("\"\\/\b\f\n\r\t"[i]); pos++;
                }
            }
            string value = b.ToString();
            Validate(value); return value;
        }

        public static string Write(object value, int limit = Reply)
        {
            var b = new StringBuilder();
            Put(b, value, 0, limit);
            string text = b.ToString();
            if (Utf8.GetByteCount(text) > limit) throw new FormatException();
            return text;
        }

        static void Quote(StringBuilder b, string value, int limit)
        {
            if (value.Length > limit - b.Length) throw new FormatException();
            Validate(value);
            b.Append('"');
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (char.IsControl(c) || c == '\u2028' || c == '\u2029') b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            b.Append('"');
        }

        static void Put(StringBuilder b, object v, int depth, int limit)
        {
            if (b.Length > limit) throw new FormatException();
            if (v == null) b.Append("null");
            else if (v is string) Quote(b, (string)v, limit);
            else if (v is bool) b.Append((bool)v ? "true" : "false");
            else if (v is int || v is long) b.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
            else if (v is double && !double.IsInfinity((double)v) && !double.IsNaN((double)v))
                b.Append(((double)v).ToString("R", CultureInfo.InvariantCulture));
            else
            {
                if (depth >= Depth) throw new FormatException();
                bool first = true;
                if (v is McpObject)
                {
                    b.Append('{');
                    foreach (var pair in (McpObject)v)
                    {
                        if (!first) b.Append(',');
                        first = false;
                        Quote(b, pair.Key, limit); b.Append(':');
                        Put(b, pair.Value, depth + 1, limit);
                    }
                    b.Append('}');
                }
                else if (v is IEnumerable)
                {
                    b.Append('[');
                    foreach (object item in (IEnumerable)v)
                    {
                        if (!first) b.Append(',');
                        first = false;
                        Put(b, item, depth + 1, limit);
                    }
                    b.Append(']');
                }
                else throw new FormatException();
            }
        }
    }
}
