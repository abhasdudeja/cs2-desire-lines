using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CS2Od
{
    /// <summary>Small JSON writer: tracks commas itself. Numbers are written invariant, NaN / infinity become null.</summary>
    public sealed class OdJsonWriter
    {
        private readonly StringBuilder _sb = new StringBuilder(1024);
        private readonly Stack<bool> _first = new Stack<bool>();
        private bool _afterKey;

        public override string ToString() => _sb.ToString();

        private void Sep()
        {
            if (_afterKey)
            {
                _afterKey = false;
                return;
            }
            if (_first.Count > 0)
            {
                if (_first.Peek())
                {
                    _first.Pop();
                    _first.Push(false);
                }
                else
                {
                    _sb.Append(',');
                }
            }
        }

        public OdJsonWriter Obj()
        {
            Sep();
            _sb.Append('{');
            _first.Push(true);
            return this;
        }

        public OdJsonWriter EndObj()
        {
            _first.Pop();
            _sb.Append('}');
            return this;
        }

        public OdJsonWriter Arr()
        {
            Sep();
            _sb.Append('[');
            _first.Push(true);
            return this;
        }

        public OdJsonWriter EndArr()
        {
            _first.Pop();
            _sb.Append(']');
            return this;
        }

        public OdJsonWriter Key(string key)
        {
            Sep();
            AppendString(_sb, key);
            _sb.Append(':');
            _afterKey = true;
            return this;
        }

        public OdJsonWriter Str(string v)
        {
            Sep();
            if (v == null)
                _sb.Append("null");
            else
                AppendString(_sb, v);
            return this;
        }

        public OdJsonWriter Num(double v, int decimals = -1)
        {
            Sep();
            _sb.Append(FormatNumber(v, decimals));
            return this;
        }

        public OdJsonWriter Int(long v)
        {
            Sep();
            _sb.Append(v.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public OdJsonWriter Bool(bool v)
        {
            Sep();
            _sb.Append(v ? "true" : "false");
            return this;
        }

        public OdJsonWriter Null()
        {
            Sep();
            _sb.Append("null");
            return this;
        }

        /// <summary>Appends an already serialized JSON value.</summary>
        public OdJsonWriter Raw(string json)
        {
            Sep();
            _sb.Append(json);
            return this;
        }

        public OdJsonWriter P(string key, string v) => Key(key).Str(v);
        public OdJsonWriter P(string key, double v, int decimals = -1) => Key(key).Num(v, decimals);
        public OdJsonWriter P(string key, long v) => Key(key).Int(v);
        public OdJsonWriter P(string key, int v) => Key(key).Int(v);
        public OdJsonWriter P(string key, bool v) => Key(key).Bool(v);

        public static string FormatNumber(double v, int decimals)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                return "null";
            if (decimals >= 0)
            {
                if (decimals > 9)
                    decimals = 9;
                string t = Math.Round(v, decimals).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                if (decimals > 0 && t.IndexOf('.') >= 0)
                {
                    t = t.TrimEnd('0');
                    if (t.EndsWith(".", StringComparison.Ordinal))
                        t = t.Substring(0, t.Length - 1);
                }
                return t == "-0" ? "0" : t;
            }
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        public static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>Minimal JSON reader: objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;, numbers double, plus string, bool and null.</summary>
    public static class OdJsonReader
    {
        public static object Parse(string text)
        {
            int i = 0;
            object v = Value(text, ref i);
            Skip(text, ref i);
            if (i != text.Length)
                throw new FormatException("trailing characters in JSON at " + i);
            return v;
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r'))
                i++;
        }

        private static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length)
                throw new FormatException("unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return d;
                }
                while (true)
                {
                    Skip(s, ref i);
                    string k = Str(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':')
                        throw new FormatException("expected ':' at " + i);
                    i++;
                    d[k] = Value(s, ref i);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (i < s.Length && s[i] == '}')
                    {
                        i++;
                        return d;
                    }
                    throw new FormatException("expected ',' or '}' at " + i);
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return l;
                }
                while (true)
                {
                    l.Add(Value(s, ref i));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (i < s.Length && s[i] == ']')
                    {
                        i++;
                        return l;
                    }
                    throw new FormatException("expected ',' or ']' at " + i);
                }
            }
            if (c == '"')
                return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0)
            {
                i += 4;
                return true;
            }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0)
            {
                i += 5;
                return false;
            }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0)
            {
                i += 4;
                return null;
            }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
                i++;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                throw new FormatException("bad JSON value at " + start);
            return num;
        }

        private static string Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"')
                throw new FormatException("expected string at " + i);
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"')
                    return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (i >= s.Length)
                    break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length)
                            throw new FormatException("bad \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("unterminated string");
        }

        // ---- typed helpers over the parsed tree -------------------------------------------------------------------------------

        public static double D(object o, double fallback = 0.0) => o is double d ? d : fallback;
        public static int I(object o, int fallback = 0) => o is double d ? (int)d : fallback;
        public static long L(object o, long fallback = 0) => o is double d ? (long)d : fallback;
        public static string S(object o) => o as string;
        public static bool B(object o, bool fallback = false) => o is bool b ? b : fallback;

        public static object Get(object o, string key)
        {
            return o is Dictionary<string, object> d && d.TryGetValue(key, out object v) ? v : null;
        }
    }
}
