using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DacEqSwitcher
{
    /// A JSON object. Values are Obj, List&lt;object&gt;, string, double, bool or null.
    sealed class Obj : Dictionary<string, object>
    {
        public string Str(string key, string otherwise = null) => TryGetValue(key, out var v) && v is string s ? s : otherwise;
        public bool Flag(string key, bool otherwise = false) => TryGetValue(key, out var v) && v is bool b ? b : otherwise;
        public Obj Sub(string key) => TryGetValue(key, out var v) ? v as Obj : null;
        public List<object> Items(string key) => TryGetValue(key, out var v) && v is List<object> l ? l : new List<object>();

        public double Num(string key, double otherwise = 0)
        {
            if (!TryGetValue(key, out var v)) return otherwise;
            return v is double d ? d : v is int i ? i : v is bool b ? (b ? 1 : 0) : otherwise;
        }

        public int Int(string key, int otherwise = 0) => (int)Math.Round(Num(key, otherwise));
    }

    /// A small JSON reader and writer. The ones that come with .NET Framework load several megabytes
    /// of other libraries, which would stay in memory while the app sits in the tray.
    static class Json
    {
        const int MaxDepth = 64;

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> map:
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, kv.Key);
                        sb.Append(':');
                        Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case IEnumerable list:
                    sb.Append('[');
                    bool start = true;
                    foreach (var item in list)
                    {
                        if (!start) sb.Append(',');
                        start = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    break;
                default: sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); break;   // whole numbers
            }
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        /// Throws FormatException if the text isn't valid JSON.
        public static object Parse(string text)
        {
            int at = 0;
            var value = Value(text, ref at, 0);
            Space(text, ref at);
            if (at != text.Length) throw Bad(at);
            return value;
        }

        static FormatException Bad(int at) => new FormatException("Invalid JSON at character " + at);

        static void Space(string s, ref int at)
        {
            while (at < s.Length && (s[at] == ' ' || s[at] == '\t' || s[at] == '\r' || s[at] == '\n')) at++;
        }

        static bool Take(string s, ref int at, char c)
        {
            Space(s, ref at);
            if (at >= s.Length || s[at] != c) return false;
            at++;
            return true;
        }

        static object Value(string s, ref int at, int depth)
        {
            if (depth > MaxDepth) throw Bad(at);
            Space(s, ref at);
            if (at >= s.Length) throw Bad(at);
            switch (s[at])
            {
                case '{': return Map(s, ref at, depth);
                case '[': return Array(s, ref at, depth);
                case '"': return Text(s, ref at);
                case 't': return Word(s, ref at, "true", true);
                case 'f': return Word(s, ref at, "false", false);
                case 'n': return Word(s, ref at, "null", null);
                default: return Number(s, ref at);
            }
        }

        static object Word(string s, ref int at, string word, object value)
        {
            if (string.CompareOrdinal(s, at, word, 0, word.Length) != 0) throw Bad(at);
            at += word.Length;
            return value;
        }

        static object Number(string s, ref int at)
        {
            int start = at;
            while (at < s.Length && "+-0123456789.eE".IndexOf(s[at]) >= 0) at++;
            if (!double.TryParse(s.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) throw Bad(start);
            return d;
        }

        static Obj Map(string s, ref int at, int depth)
        {
            var map = new Obj();
            at++;
            if (Take(s, ref at, '}')) return map;
            do
            {
                Space(s, ref at);
                if (at >= s.Length || s[at] != '"') throw Bad(at);
                string key = Text(s, ref at);
                if (!Take(s, ref at, ':')) throw Bad(at);
                map[key] = Value(s, ref at, depth + 1);
            }
            while (Take(s, ref at, ','));
            if (!Take(s, ref at, '}')) throw Bad(at);
            return map;
        }

        static List<object> Array(string s, ref int at, int depth)
        {
            var list = new List<object>();
            at++;
            if (Take(s, ref at, ']')) return list;
            do list.Add(Value(s, ref at, depth + 1));
            while (Take(s, ref at, ','));
            if (!Take(s, ref at, ']')) throw Bad(at);
            return list;
        }

        static string Text(string s, ref int at)
        {
            var sb = new StringBuilder();
            for (at++; at < s.Length; at++)
            {
                char c = s[at];
                if (c == '"') { at++; return sb.ToString(); }
                if (c != '\\') { sb.Append(c); continue; }
                if (++at >= s.Length) break;
                switch (s[at])
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (at + 4 >= s.Length || !ushort.TryParse(s.Substring(at + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code)) throw Bad(at);
                        sb.Append((char)code);
                        at += 4;
                        break;
                    default: sb.Append(s[at]); break;
                }
            }
            throw Bad(at);
        }
    }
}
