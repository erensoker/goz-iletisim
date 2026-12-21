using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GozIletisim.Core
{
    /// <summary>Küçük, bağımlılıksız JSON okuyucu/yazıcı (ayar ve ekran dosyaları için).</summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            int i = 0;
            object v = ParseValue(text, ref i);
            SkipWs(text, ref i);
            if (i < text.Length) throw Err(text, i, "beklenmeyen karakter");
            return v;
        }

        static Exception Err(string s, int i, string msg)
        {
            int line = 1;
            for (int k = 0; k < i && k < s.Length; k++) if (s[k] == '\n') line++;
            return new FormatException("JSON hatası (satır " + line + "): " + msg);
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '﻿') { i++; continue; }
                // // yorum satırlarına izin ver (ekran dosyasını elle düzenlerken işe yarar)
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    while (i < s.Length && s[i] != '\n') i++;
                    continue;
                }
                break;
            }
        }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw Err(s, i, "dosya erken bitti");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && Match(s, i, "true")) { i += 4; return true; }
            if (c == 'f' && Match(s, i, "false")) { i += 5; return false; }
            if (c == 'n' && Match(s, i, "null")) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        static bool Match(string s, int i, string w) => string.CompareOrdinal(s, i, w, 0, w.Length) == 0;

        static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw Err(s, i, "anahtar bekleniyordu");
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw Err(s, i, "':' bekleniyordu");
                i++;
                d[key] = ParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',')
                {
                    i++;
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == '}') { i++; return d; } // sondaki virgüle izin ver
                    continue;
                }
                if (i < s.Length && s[i] == '}') { i++; return d; }
                throw Err(s, i, "',' veya '}' bekleniyordu");
            }
        }

        static List<object> ParseArray(string s, ref int i)
        {
            var l = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return l; }
            while (true)
            {
                l.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',')
                {
                    i++;
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ']') { i++; return l; }
                    continue;
                }
                if (i < s.Length && s[i] == ']') { i++; return l; }
                throw Err(s, i, "',' veya ']' bekleniyordu");
            }
        }

        static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber));
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            throw Err(s, i, "kapanmamış metin");
        }

        static double ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (start == i) throw Err(s, i, "geçersiz değer");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        // ---------- yazma ----------
        public static string Write(object v, int indent = 0)
        {
            var sb = new StringBuilder();
            WriteValue(sb, v, indent);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object v, int ind)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string str) { WriteString(sb, str); return; }
            if (v is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (v is IDictionary<string, object> d)
            {
                sb.Append("{\n");
                int n = 0;
                foreach (var kv in d)
                {
                    sb.Append(' ', ind + 2);
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    WriteValue(sb, kv.Value, ind + 2);
                    if (++n < d.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', ind).Append('}');
                return;
            }
            if (v is System.Collections.IEnumerable e)
            {
                sb.Append('[');
                bool first = true;
                foreach (var x in e) { if (!first) sb.Append(", "); first = false; WriteValue(sb, x, ind); }
                sb.Append(']');
                return;
            }
            sb.Append(Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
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
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------- yardımcılar ----------
        public static string Str(this IDictionary<string, object> d, string k, string def = null)
            => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : def;

        public static double Num(this IDictionary<string, object> d, string k, double def)
            => d != null && d.TryGetValue(k, out var v) && v is double x ? x : def;

        public static bool Bool(this IDictionary<string, object> d, string k, bool def)
            => d != null && d.TryGetValue(k, out var v) && v is bool x ? x : def;

        public static List<object> Arr(this IDictionary<string, object> d, string k)
            => d != null && d.TryGetValue(k, out var v) ? v as List<object> : null;
    }
}
